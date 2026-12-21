using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, the steps 6 to 8 repair round, repair 2 (the entry check): the
/// Logging pane shows the tuning steps its chords use. A coarse step changed
/// in the tuning layer reaches the pane through the window's poll, with no
/// key pressed in the pane, and the pane's Ctrl+Up then tunes by exactly the
/// step it shows. An unchanged tick writes nothing a screen reader would hear.
/// </summary>
/// <remarks>
/// <para><b>Windowless, proved:</b> the test class runs on an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>); the pane is
/// a real <see cref="RadioPaneControl"/> built on a private STA thread and
/// never hosted, so it has no presentation source (asserted), as in
/// <see cref="BandFieldTests"/>. The window is an uninitialized
/// <see cref="MainWindow"/>; the radio is <see cref="TuningDoorTargetTests.Station"/>'s
/// vendored radio on a fake transport that writes nowhere. The tuning layer
/// is the real one, through <see cref="KeyCommands.DoCommand(System.Windows.Forms.Keys, bool)"/>.
/// <see cref="QuietRun"/> diverts every earcon and utterance.</para>
/// <para><b>What this cannot see:</b> the 100 ms timer itself (the poll's call
/// is pinned in the source below), and what a screen reader says.</para>
/// </remarks>
public sealed class LoggingPaneStepsShownTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly VerbosityLevel _verbosityBefore;

    public LoggingPaneStepsShownTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;

    private sealed class Bench : IDisposable
    {
        public readonly TuningDoorTargetTests.Station S = new(split: false);
        public readonly RadioPaneControl Pane;

        public Bench(MainWindow.UIMode mode)
        {
            S.Main.CurrentAudioConfig = new AudioOutputConfig { TuneDebounceEnabled = false };
            S.Tuning.ApplyStepSizes(1000, 10, speak: false);
            // Powered, as the pane asks (IsRadioPowered).
            typeof(AllRadios).GetField("poByte", Any)!.SetValue(S.Rig, (byte)1);
            Pane = new RadioPaneControl();
            Assert.Null(PresentationSource.FromVisual(Pane));
            typeof(MainWindow).GetField("LoggingRadioPane", Any)!.SetValue(S.Main, Pane);
            S.Main.WireLoggingRadioPane(Pane);
            typeof(MainWindow).GetProperty(nameof(MainWindow.ActiveUIMode))!.GetSetMethod(nonPublic: true)!
                .Invoke(S.Main, new object[] { mode });
            Pane.UpdateFromRadio();   // what entering Logging mode does
        }

        /// <summary>Open the tuning layer, pick the coarse step, walk it one along, keep it.</summary>
        public void NextCoarseStepInTheLayer()
        {
            var commands = new KeyCommands(new KeyCommandContext
            {
                GetRigControl = () => S.Rig,
                GetPower = () => true,
                GetMainWindow = () => S.Main,
            }, setDefault: true);
            commands.LayerWindowProbe = () => null;
            foreach (var k in new[] { System.Windows.Forms.Keys.J | System.Windows.Forms.Keys.Control,
                System.Windows.Forms.Keys.T, System.Windows.Forms.Keys.C, System.Windows.Forms.Keys.Up,
                System.Windows.Forms.Keys.Return })
                Assert.True(commands.DoCommand(k, fromDialog: false));
            Assert.Null(commands.LiveValueLayer);
        }

        public void Dispose() => S.Dispose();
    }

    [Fact]
    public void A_coarse_step_changed_in_the_tuning_layer_shows_in_the_pane_and_is_the_step_its_chord_tunes_by()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            string before = b.Pane.TuneStepBox.Text;
            Assert.Equal(b.S.Tuning.DescribeTuningSteps(), before);

            b.NextCoarseStepInTheLayer();
            int coarse = b.S.Tuning.CoarseTuneStep;
            Assert.NotEqual(1000, coarse);

            b.S.Main.RefreshLoggingPane();             // the poll; no key in the pane
            Assert.Equal(b.S.Tuning.DescribeTuningSteps(), b.Pane.TuneStepBox.Text);
            Assert.NotEqual(before, b.Pane.TuneStepBox.Text);
            Assert.Equal(b.Pane.TuneStepBox.Text, AutomationProperties.GetName(b.Pane.TuneStepBox));

            // The step shown is the step the chord tunes by.
            Assert.True(b.Pane.HandlePaneKey(Key.Up, ModifierKeys.Control));
            var tunes = b.S.Tunes();
            Assert.Single(tunes);
            Assert.Equal(0, tunes[0].Slice);
            Assert.Equal(14_100_000UL + (ulong)coarse, tunes[0].Hz);
        });
    }

    [Fact]
    public void Outside_logging_mode_the_poll_leaves_the_pane_alone()
    {
        // The control for the test above: the refresh is the poll's, and only
        // in Logging mode, where the pane is on screen.
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Radio);
            string before = b.Pane.TuneStepBox.Text;
            b.NextCoarseStepInTheLayer();
            b.S.Main.RefreshLoggingPane();
            Assert.Equal(before, b.Pane.TuneStepBox.Text);
            Assert.NotEqual(b.S.Tuning.DescribeTuningSteps(), b.Pane.TuneStepBox.Text);
        });
    }

    [Fact]
    public void An_unchanged_tick_writes_no_text_and_no_name()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var boxes = new[] { b.Pane.FreqBox, b.Pane.ModeBox, b.Pane.BandBox, b.Pane.TuneStepBox };
            int texts = 0, names = 0;
            var nameProperty = DependencyPropertyDescriptor.FromProperty(AutomationProperties.NameProperty, typeof(TextBox));
            foreach (var box in boxes)
            {
                box.TextChanged += (_, _) => texts++;
                nameProperty.AddValueChanged(box, (_, _) => names++);
            }
            b.S.Main.RefreshLoggingPane();
            b.S.Main.RefreshLoggingPane();
            Assert.Equal(0, texts);
            Assert.Equal(0, names);

            // Positive control: a change is written, once.
            b.NextCoarseStepInTheLayer();
            b.S.Main.RefreshLoggingPane();
            b.S.Main.RefreshLoggingPane();
            Assert.Equal(1, texts);
            Assert.Equal(1, names);
        });
    }

    // ---------------- Repair round 2, repair 1: the reader's place is kept ----------------
    //
    // The entry recheck of repair round 1 (Codex): the poll writes a changed
    // text into a read-only box, and that put the caret and selection back at
    // the start, so an operator reading the pane with the arrows lost their
    // place at every change. Its two reproductions are the first two tests.

    [Fact]
    public void Another_client_s_frequency_report_keeps_the_reading_place_in_the_frequency_box()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var box = b.Pane.FreqBox;
            string before = box.Text;
            box.Select(3, 2);
            b.S.Main.RefreshLoggingPane();                // unchanged: the control
            Assert.Equal((3, 2), (box.SelectionStart, box.SelectionLength));

            b.S.Reports(0, 14.250);
            Assert.Equal(14_250_000UL, b.S.Rig.RXFrequency);
            b.S.Main.RefreshLoggingPane();
            Assert.NotEqual(before, box.Text);
            Assert.Contains("14.250", box.Text, StringComparison.Ordinal);
            Assert.Contains("14.250", AutomationProperties.GetName(box), StringComparison.Ordinal);
            Assert.Equal((3, 2), (box.SelectionStart, box.SelectionLength));
        });
    }

    [Fact]
    public void A_coarse_step_changed_in_the_tuning_layer_keeps_the_reading_place_in_the_steps_box()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var box = b.Pane.TuneStepBox;
            string before = box.Text;
            box.Select(7, 1);
            b.NextCoarseStepInTheLayer();
            b.S.Main.RefreshLoggingPane();
            Assert.NotEqual(before, box.Text);
            Assert.Equal(b.S.Tuning.DescribeTuningSteps(), box.Text);
            Assert.Equal((7, 1), (box.SelectionStart, box.SelectionLength));
        });
    }

    /// <summary>
    /// Every one of the four boxes keeps the place on a change, and a change
    /// that leaves the text shorter than the place cuts the place to the new
    /// end. Each changed box raises one text change, no more.
    /// </summary>
    [Theory]
    [InlineData("FreqBox")]
    [InlineData("ModeBox")]
    [InlineData("BandBox")]
    [InlineData("TuneStepBox")]
    public void Every_box_keeps_the_reading_place_and_a_shorter_text_cuts_it_to_the_end(string which)
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var pane = b.Pane;
            string value = "a first value, long enough to read";
            switch (which)
            {
                case "FreqBox": pane.FormatFrequency = _ => value; break;
                case "ModeBox": pane.GetMode = () => value; break;
                case "BandBox": pane.GetBandName = _ => value; break;
                case "TuneStepBox": pane.DescribeTuningSteps = () => value; break;
            }
            pane.UpdateFromRadio();
            var box = (TextBox)typeof(RadioPaneControl).GetField(which, Any)!.GetValue(pane)!;
            int texts = 0;
            box.TextChanged += (_, _) => texts++;

            // A change of the same length or longer keeps the place exactly.
            box.Select(5, 4);
            value = "a second value, longer than the first one was";
            pane.UpdateFromRadio();
            Assert.Contains("a second value", box.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal((5, 4), (box.SelectionStart, box.SelectionLength));
            Assert.Equal(1, texts);

            // A shorter text: the place is cut to the new end.
            int length = box.Text.Length;
            box.Select(length - 3, 3);
            value = "c";
            pane.UpdateFromRadio();
            int now = box.Text.Length;
            Assert.True(now < length - 3, "the new text must end before the old place");
            Assert.Equal((now, 0), (box.SelectionStart, box.SelectionLength));
            Assert.Equal(2, texts);

            // Unchanged: nothing written, the place untouched.
            box.Select(0, 1);
            pane.UpdateFromRadio();
            Assert.Equal((0, 1), (box.SelectionStart, box.SelectionLength));
            Assert.Equal(2, texts);
        });
    }

    // ---------------- Repair round 3, repair 3: the selection keeps its direction ----------------
    //
    // The entry recheck of repair round 2 (Codex): Select(start, length)
    // rebuilds a FORWARD selection, so after a changed refresh a backward
    // selection's moving end jumped to the other side, and the next
    // Shift+Left shrank the selection instead of growing it. The real WPF
    // selection commands (what Shift+Left and Shift+Right run) drive these.

    private static void Left(TextBox box) => EditingCommands.SelectLeftByCharacter.Execute(null, box);

    private static void Right(TextBox box) => EditingCommands.SelectRightByCharacter.Execute(null, box);

    [Fact]
    public void A_backward_selection_in_the_steps_box_still_grows_left_after_the_tuning_layer_changes_a_step()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var box = b.Pane.TuneStepBox;
            box.Select(8, 0);
            Left(box);
            Left(box);
            Assert.Equal((6, 2), (box.SelectionStart, box.SelectionLength));
            b.S.Main.RefreshLoggingPane();                // unchanged: the control
            Left(box);
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));

            string before = box.Text;
            b.NextCoarseStepInTheLayer();
            b.S.Main.RefreshLoggingPane();
            Assert.NotEqual(before, box.Text);
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));
            Left(box);
            Assert.Equal((4, 4), (box.SelectionStart, box.SelectionLength));
        });
    }

    [Fact]
    public void A_backward_selection_in_the_frequency_box_still_grows_left_after_another_client_s_report()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var box = b.Pane.FreqBox;
            box.Select(8, 0);
            Left(box);
            Left(box);
            b.S.Main.RefreshLoggingPane();                // unchanged: the control
            Left(box);
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));

            string before = box.Text;
            b.S.Reports(0, 14.250);
            b.S.Main.RefreshLoggingPane();
            Assert.NotEqual(before, box.Text);
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));
            Left(box);
            Assert.Equal((4, 4), (box.SelectionStart, box.SelectionLength));
        });
    }

    /// <summary>
    /// The forward control: a forward selection stays forward across an
    /// unchanged poll and a changed one, and Shift+Right still grows it.
    /// </summary>
    [Fact]
    public void A_forward_selection_still_grows_right_after_a_change()
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var box = b.Pane.FreqBox;
            box.Select(5, 0);
            Right(box);
            Right(box);
            b.S.Main.RefreshLoggingPane();                // unchanged
            Right(box);
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));

            b.S.Reports(0, 14.250);
            b.S.Main.RefreshLoggingPane();
            Assert.Equal((5, 3), (box.SelectionStart, box.SelectionLength));
            Right(box);
            Assert.Equal((5, 4), (box.SelectionStart, box.SelectionLength));
        });
    }

    /// <summary>
    /// Every box: a backward selection keeps its direction across a change,
    /// and one cut by a shorter text keeps its moving end at the start.
    /// </summary>
    [Theory]
    [InlineData("FreqBox")]
    [InlineData("ModeBox")]
    [InlineData("BandBox")]
    [InlineData("TuneStepBox")]
    public void Every_box_keeps_a_backward_selection_backward_and_a_cut_one_too(string which)
    {
        Run(() =>
        {
            using var b = new Bench(MainWindow.UIMode.Logging);
            var pane = b.Pane;
            string value = "a first value, long enough to read";
            switch (which)
            {
                case "FreqBox": pane.FormatFrequency = _ => value; break;
                case "ModeBox": pane.GetMode = () => value; break;
                case "BandBox": pane.GetBandName = _ => value; break;
                case "TuneStepBox": pane.DescribeTuningSteps = () => value; break;
            }
            pane.UpdateFromRadio();
            var box = (TextBox)typeof(RadioPaneControl).GetField(which, Any)!.GetValue(pane)!;

            box.Select(12, 0);
            Left(box);
            Left(box);
            Left(box);
            value = "a second value, longer than the first one was";
            pane.UpdateFromRadio();
            Assert.Equal((9, 3), (box.SelectionStart, box.SelectionLength));
            Left(box);
            Assert.Equal((8, 4), (box.SelectionStart, box.SelectionLength));

            // Cut by a shorter text: the anchor comes back to the new end and
            // the moving end stays where it was, so Shift+Left still grows it.
            value = which == "FreqBox" ? "012345" : "0123456789";   // the frequency box adds " MHz"
            pane.UpdateFromRadio();
            Assert.Equal(10, box.Text.Length);                      // ends inside the old selection
            Assert.Equal((8, 2), (box.SelectionStart, box.SelectionLength));
            Left(box);
            Assert.Equal((7, 3), (box.SelectionStart, box.SelectionLength));
        });
    }

    [Fact]
    public void The_window_s_poll_refreshes_the_pane()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string main = Source("JJFlexWpf", "MainWindow.xaml.cs");
        int status = main.IndexOf("public void UpdateStatus()", StringComparison.Ordinal);
        Assert.True(status > 0);
        int end = main.IndexOf("\n    }\n", status, StringComparison.Ordinal);
        if (end < 0) end = main.IndexOf("\n    }\r\n", status, StringComparison.Ordinal);
        string body = main.Substring(status, end - status);
        Assert.Contains("RefreshLoggingPane();", body, StringComparison.Ordinal);
    }

    private static string Source(params string[] parts)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "JJFlexRadio.sln")))
            dir = Path.GetDirectoryName(dir)!;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray())).Replace("\r\n", "\n");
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The test thread did not finish.");
        if (failure != null) throw failure;
    }
}
