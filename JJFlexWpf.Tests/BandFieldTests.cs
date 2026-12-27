using System.IO;
using System.Threading;
using System.Windows.Input;
using HamBands;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 step 7, Home's Band field (design 10; Q4, taken as recommended
/// 2026-12-16 17:23): first in the Receiver group, it shows the band the
/// active slice is on, or that it is on none, and its Up, Down, Home and End
/// go through the band keys' own code rather than moving the shown value.
/// </summary>
/// <remarks>
/// <b>Windowless, proved:</b> the pure helpers on the test thread, which
/// asserts MTA (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>),
/// and one <see cref="CycleFieldControl"/>, a UserControl never put in a
/// window, on a private STA thread, driven through <c>HandleKey</c> as
/// <see cref="CycleFieldSequenceTests"/> drives it. The panel itself is read
/// from source for where the field sits and what it is wired to.
/// <b>What this cannot see:</b> what the screen reader says on a band change
/// while the field has focus, which is a press at the bench.
/// </remarks>
public sealed class BandFieldTests
{
    public BandFieldTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Lexicon.Load(Lexicon.Partitions);
    }

    [Fact]
    public void The_options_are_the_stepped_bands_lowest_first_then_none()
    {
        string[] options = ScreenFieldsPanel.BandFieldOptions();
        Assert.Equal(FreqOutHandlers.SteppedBands.Count + 1, options.Length);
        Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m160), options[0]);
        Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m6), options[^2]);
        Assert.Equal(Lexicon.Get("settings.band.field_no_band"), options[^1]);
    }

    [Fact]
    public void A_frequency_shows_its_band_or_none()
    {
        string[] options = ScreenFieldsPanel.BandFieldOptions();
        Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m20), options[ScreenFieldsPanel.BandFieldIndex(14_225_000)]);
        Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m60), options[ScreenFieldsPanel.BandFieldIndex(5_357_000)]);
        Assert.Equal(options.Length - 1, ScreenFieldsPanel.BandFieldIndex(12_000_000));
    }

    [Fact]
    public void Up_down_home_and_end_go_to_the_band_keys_and_nothing_else_is_taken()
    {
        var steps = new List<int>();
        var ends = new List<bool>();
        Assert.True(ScreenFieldsPanel.BandFieldKey(Key.Up, steps.Add, ends.Add));
        Assert.True(ScreenFieldsPanel.BandFieldKey(Key.Down, steps.Add, ends.Add));
        Assert.True(ScreenFieldsPanel.BandFieldKey(Key.Home, steps.Add, ends.Add));
        Assert.True(ScreenFieldsPanel.BandFieldKey(Key.End, steps.Add, ends.Add));
        Assert.Equal(new[] { +1, -1 }, steps);
        Assert.Equal(new[] { false, true }, ends);
        Assert.False(ScreenFieldsPanel.BandFieldKey(Key.Left, steps.Add, ends.Add));
        Assert.False(ScreenFieldsPanel.BandFieldKey(Key.Space, steps.Add, ends.Add));
        // With nothing wired the keys are still the field's: no cycling the shown band.
        Assert.True(ScreenFieldsPanel.BandFieldKey(Key.Up, null, null));
    }

    /// <summary>#1542: a key held down is the field's and does nothing; each real press steps once, however close together.</summary>
    [Fact]
    public void A_held_key_steps_one_band_per_press()
    {
        Run(() =>
        {
            var steps = new List<int>();
            var ends = new List<bool>();
            var c = new CycleFieldControl();
            c.Setup("Band", ScreenFieldsPanel.BandFieldOptions(), 5);
            c.KeyFirst = key => ScreenFieldsPanel.BandFieldKey(key, steps.Add, ends.Add, c.KeyIsRepeat);
            foreach (var key in new[] { Key.Down, Key.End })
            {
                Assert.True(c.HandleKey(key));
                for (int i = 0; i < 5; i++) Assert.True(c.HandleKey(key, isRepeat: true));
            }
            Assert.Equal(new[] { -1 }, steps);
            Assert.Equal(new[] { true }, ends);
            Assert.True(c.HandleKey(Key.Down));
            Assert.True(c.HandleKey(Key.Down));
            Assert.Equal(new[] { -1, -1, -1 }, steps);
            Assert.Equal(5, c.SelectedIndex);
        });
        // The panel wires it: the field's own flag reaches the rule.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "JJFlexRadio.sln"))) root = root.Parent;
        string panel = File.ReadAllText(Path.Combine(root!.FullName, "JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"));
        Assert.Contains("BandFieldKey(key, BandStep, BandToEnd, _bandControl.KeyIsRepeat)", panel);
        string field = File.ReadAllText(Path.Combine(root.FullName, "JJFlexWpf", "Controls", "CycleFieldControl.xaml.cs"));
        Assert.Contains("HandleKey(e.Key, e.IsRepeat)", field);
    }

    [Fact]
    public void A_cycle_field_with_a_key_first_owner_does_not_move_its_own_value()
    {
        Run(() =>
        {
            var steps = new List<int>();
            var c = new CycleFieldControl();
            c.Setup("Band", ScreenFieldsPanel.BandFieldOptions(), 5);
            c.KeyFirst = key => ScreenFieldsPanel.BandFieldKey(key, steps.Add, null);
            // After EACH key (the steps 6 to 8 repair round, repair 6): an Up
            // that moved the shown value and a Down that moved it back would
            // cancel out in a check made only at the end.
            Assert.True(c.HandleKey(Key.Up));
            Assert.Equal(5, c.SelectedIndex);
            Assert.Equal(new[] { +1 }, steps);
            Assert.True(c.HandleKey(Key.Down));
            Assert.Equal(5, c.SelectedIndex);
            Assert.Equal(new[] { +1, -1 }, steps);

            // Positive control: without an owner the same field cycles.
            var plain = new CycleFieldControl();
            plain.Setup("Band", ScreenFieldsPanel.BandFieldOptions(), 5);
            Assert.True(plain.HandleKey(Key.Up));
            Assert.Equal(6, plain.SelectedIndex);
        });
    }

    /// <summary>
    /// The field as Home runs it, on the vendored radio: each key moves the
    /// radio's receive slice and leaves the shown band alone, and each poll
    /// then shows the band the radio is on. Asserted after every key and every
    /// poll (repair 6), never only at the end.
    /// </summary>
    [Fact]
    public void Each_key_moves_the_radio_and_each_poll_shows_where_it_went()
    {
        Run(() =>
        {
            using var s = new TuningDoorTargetTests.Station(split: false);
            s.Main.CurrentAudioConfig = new AudioOutputConfig { TuneDebounceEnabled = false };
            var (step, toEnd) = MainWindow.BandFieldDoors(() => s.Tuning);
            var c = new CycleFieldControl();
            c.Setup("Band", ScreenFieldsPanel.BandFieldOptions(), ScreenFieldsPanel.BandFieldIndex(s.Rig.RXFrequency));
            c.KeyFirst = key => ScreenFieldsPanel.BandFieldKey(key, step, toEnd);
            string[] options = ScreenFieldsPanel.BandFieldOptions();
            void Poll() => c.SelectedIndex = ScreenFieldsPanel.BandFieldIndex(s.Rig.RXFrequency);   // as PollReceiver does
            string Shown() => options[c.SelectedIndex];
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m20), Shown());

            Assert.True(c.HandleKey(Key.Up));
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m20), Shown());     // the key moved the radio, not the field
            Assert.Equal(Bands.BandNames.m17, Bands.Query(s.Rig.RXFrequency)!.Band);
            s.AnswerLastTune(ok: true);
            Poll();
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m17), Shown());

            Assert.True(c.HandleKey(Key.Down));
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m17), Shown());
            Assert.Equal(Bands.BandNames.m20, Bands.Query(s.Rig.RXFrequency)!.Band);
            s.AnswerLastTune(ok: true);
            Poll();
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m20), Shown());

            Assert.True(c.HandleKey(Key.End));
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m20), Shown());
            Assert.Equal(Bands.BandNames.m6, Bands.Query(s.Rig.RXFrequency)!.Band);
            s.AnswerLastTune(ok: true);
            Poll();
            Assert.Equal(FreqOutHandlers.BandWords(Bands.BandNames.m6), Shown());
        });
    }

    /// <summary>
    /// Repair 6: the Band field's value is the radio's, so its value pattern
    /// is read-only and refuses a value set through it. Positive control: a
    /// field that is not read-only still takes one.
    /// </summary>
    [Fact]
    public void The_band_field_s_value_cannot_be_set_through_ui_automation()
    {
        Run(() =>
        {
            string[] options = ScreenFieldsPanel.BandFieldOptions();
            var c = new CycleFieldControl();
            c.Setup("Band", options, 5);
            c.ValueReadOnly = true;
            Assert.Null(System.Windows.PresentationSource.FromVisual(c));
            var value = (System.Windows.Automation.Provider.IValueProvider)System.Windows.Automation.Peers.UIElementAutomationPeer
                .CreatePeerForElement(c).GetPattern(System.Windows.Automation.Peers.PatternInterface.Value);
            Assert.True(value.IsReadOnly);
            Assert.Throws<InvalidOperationException>(() => value.SetValue(options[0]));
            Assert.Equal(5, c.SelectedIndex);

            var plain = new CycleFieldControl();
            plain.Setup("Band", options, 5);
            var plainValue = (System.Windows.Automation.Provider.IValueProvider)System.Windows.Automation.Peers.UIElementAutomationPeer
                .CreatePeerForElement(plain).GetPattern(System.Windows.Automation.Peers.PatternInterface.Value);
            Assert.False(plainValue.IsReadOnly);
            plainValue.SetValue(options[0]);
            Assert.Equal(0, plain.SelectedIndex);
        });

        string panel = Source("JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs");
        Assert.Contains("_bandControl.ValueReadOnly = true;", panel, StringComparison.Ordinal);
    }

    [Fact]
    public void The_band_field_is_first_in_the_receiver_group_and_wired_to_the_band_keys()
    {
        string panel = Source("JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs");
        int build = panel.IndexOf("private void BuildReceiverControls()", StringComparison.Ordinal);
        Assert.True(build > 0);
        int firstAdd = panel.IndexOf("ReceiverContent.Children.Add(", build, StringComparison.Ordinal);
        Assert.Equal(firstAdd, panel.IndexOf("ReceiverContent.Children.Add(_bandControl);", build, StringComparison.Ordinal));
        Assert.Contains("_bandControl.SelectedIndex = BandFieldIndex(_rig.RXFrequency);", panel, StringComparison.Ordinal);
        // Ctrl+F1 on the field has its own answer (#1429 step 8).
        const string helpKey = "settings.band.field_help";
        int setHelp = panel.IndexOf("JJFlexHelp.SetText(_bandControl, ", StringComparison.Ordinal);
        Assert.True(setHelp > 0);
        string setHelpLine = panel.Substring(setHelp, panel.IndexOf('\n', setHelp) - setHelp);
        Assert.Contains(helpKey, setHelpLine, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(Lexicon.Get(helpKey)));
        Assert.NotEqual(helpKey, Lexicon.Get(helpKey));

        string main = Source("JJFlexWpf", "MainWindow.xaml.cs");
        // Through its doors, which move the receive slice the field shows (the
        // steps 6 to 8 repair round; TuningDoorTargetTests drives them).
        Assert.Contains("(FieldsPanel.BandStep, FieldsPanel.BandToEnd) = BandFieldDoors(() => _freqOutHandlers);", main, StringComparison.Ordinal);
        Assert.Contains("handlers()?.BandNavigate(direction, FlexBase.TuneTarget.Receive)", main, StringComparison.Ordinal);
        Assert.Contains("handlers()?.BandToEnd(highest, FlexBase.TuneTarget.Receive)", main, StringComparison.Ordinal);
    }

    private static string Source(params string[] parts)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "JJFlexRadio.sln")))
            dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }

    private static void Run(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "The test thread did not finish.");
        if (failure != null) throw failure;
    }
}
