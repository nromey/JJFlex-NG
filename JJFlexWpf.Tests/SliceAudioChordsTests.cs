using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using Keys = System.Windows.Forms.Keys;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Ctrl+Shift+Up and Down change the active slice's volume, and
/// Ctrl+Shift+Left and Right its pan, from anywhere the radio's keys work,
/// whatever the slice-row arrow settings say (#1377; Noel, 2026-12-11 12:35
/// and 12:39), and never take word selection from a text box.
/// </summary>
/// <remarks>
/// <b>Desk safety.</b> Every test asserts <c>AssertWindowless</c> (an MTA test
/// thread, where WPF refuses to build any element). Controls are built
/// unhosted on a private STA thread with no presentation source (asserted),
/// as <c>TuningChordYieldTests</c> does, and its dispatcher is shut down after.
/// The radio is an uninitialized <see cref="FlexBase"/> that is only ever
/// compared with null; the step itself lands on
/// <see cref="KeyCommands.SliceAudioStepProbe"/>, so nothing is written to any
/// radio. Speech is silenced (asserted) and read back from the recorder; the
/// settings tree is the run's throwaway one (asserted). Whether a real key
/// reaches the registry on Home, under NVDA and JAWS, is the bench's.
/// </remarks>
public sealed class SliceAudioChordsTests
{
    private const Keys CtrlShift = Keys.Control | Keys.Shift;

    /// <summary>
    /// The four chords are in the default table at Radio scope: they run in
    /// Classic and Modern, and not in Logging mode, where the log form's text
    /// boxes keep them.
    /// </summary>
    [Fact]
    public void The_four_chords_are_bound_at_Radio_scope_and_not_in_Logging_mode()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        foreach (int mode in new[] { 0, 1 })
        {
            var commands = new KeyCommands(new KeyCommandContext { GetActiveUIMode = () => mode }, setDefault: true);
            AssertBound(commands, Keys.Up | CtrlShift, CommandValues.SliceVolumeUp);
            AssertBound(commands, Keys.Down | CtrlShift, CommandValues.SliceVolumeDown);
            AssertBound(commands, Keys.Left | CtrlShift, CommandValues.SlicePanLeft);
            AssertBound(commands, Keys.Right | CtrlShift, CommandValues.SlicePanRight);
        }

        var logging = new KeyCommands(new KeyCommandContext { GetActiveUIMode = () => 2 }, setDefault: true);
        foreach (var key in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
            Assert.Null(logging.Lookup(key | CtrlShift));
    }

    /// <summary>
    /// Each chord takes ONE step of the shared path, with its own sign: Up
    /// louder, Down quieter, Left to the left, Right to the right. The control
    /// is the same press with no radio, which steps nothing.
    /// </summary>
    [Fact]
    public void Each_chord_takes_one_step_of_the_shared_path_with_its_sign()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        var steps = new List<(bool Volume, int Direction)>();
        var commands = WithRadio(steps, () => null);

        foreach (var key in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
            Assert.True(commands.DoCommand(key | CtrlShift, fromDialog: false));

        Assert.Equal(new[] { (true, 1), (true, -1), (false, -1), (false, 1) }, steps);
    }

    /// <summary>
    /// With no radio each chord says the sentence every Home key says with no
    /// radio (connect.command_needs_radio, as the tuning chords do), and steps
    /// nothing. The positive control is the previous test: the same presses
    /// with a radio step.
    /// </summary>
    [Fact]
    public void With_no_radio_each_chord_says_the_slice_rows_sentence_and_steps_nothing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        var verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        try
        {
            var steps = new List<(bool, int)>();
            var commands = new KeyCommands(new KeyCommandContext(), setDefault: true)
            {
                TuningFocusProbe = () => null,
                SliceAudioStepProbe = (v, d) => steps.Add((v, d)),
            };
            foreach (var key in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
            {
                bool handled = false;
                string? said = SpokenAfter(() => handled = commands.DoCommand(key | CtrlShift, fromDialog: false));
                Assert.True(handled);
                Assert.Equal(Lexicon.Get("connect.command_needs_radio"), said);
            }
            Assert.Empty(steps);
        }
        finally
        {
            ScreenReaderOutput.CurrentVerbosity = verbosityBefore;
        }
    }

    /// <summary>
    /// A text box (editable or read-only, and a password box) keeps all four
    /// chords: Ctrl+Shift+Left and Right select by word there. The slice row
    /// is a text box that is not text: its DisplayBox does NOT keep them, so
    /// the registry runs them before FrequencyDisplay's cursor movement ever
    /// sees the key. A button, a list item and a Home value field do not keep
    /// them either (the ruling is "from anywhere").
    /// </summary>
    [Fact]
    public void A_text_box_keeps_the_chords_and_the_slice_row_does_not()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        OnSta(() =>
        {
            var panel = new StackPanel();
            var box = new TextBox();
            var readOnly = new TextBox { IsReadOnly = true };
            var password = new PasswordBox();
            var button = new Button();
            var list = new ListBox();
            var item = new ListBoxItem { Content = "row" };
            list.Items.Add(item);
            var freq = new FrequencyDisplay();
            panel.Children.Add(box);
            panel.Children.Add(readOnly);
            panel.Children.Add(password);
            panel.Children.Add(button);
            panel.Children.Add(list);
            panel.Children.Add(freq);
            Assert.Null(System.Windows.PresentationSource.FromVisual(panel));
            Assert.Null(System.Windows.Window.GetWindow(panel));
            var value = (System.Windows.DependencyObject)System.Runtime.CompilerServices.RuntimeHelpers
                .GetUninitializedObject(typeof(ValueFieldControl));

            System.Windows.DependencyObject? focused = null;
            var steps = new List<(bool, int)>();
            var commands = WithRadio(steps, () => focused);

            foreach (var key in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
            {
                foreach (var keeps in new System.Windows.DependencyObject[] { box, readOnly, password })
                {
                    focused = keeps;
                    Assert.False(commands.DoCommand(key | CtrlShift, fromDialog: false),
                        key + " was taken from a " + keeps.GetType().Name);
                }
            }
            Assert.Empty(steps);

            foreach (var runs in new System.Windows.DependencyObject[] { freq.DisplayBox, button, item, value })
            {
                focused = runs;
                Assert.True(commands.DoCommand(Keys.Left | CtrlShift, fromDialog: false),
                    "Ctrl+Shift+Left did not run on a " + runs.GetType().Name);
            }
            Assert.Equal(4, steps.Count);
            Assert.All(steps, s => Assert.Equal((false, -1), s));
        });
    }

    /// <summary>
    /// On the slice row the plain, Shift, Ctrl and Alt Left and Right arrows
    /// are not in the table, so the registry declines them and they go on to
    /// FrequencyDisplay as before: the bare arrows and Ctrl move the caret,
    /// Shift is offered to the field first (the Frequency field's fine step),
    /// Alt is the field's (the coarse step). Only Ctrl+Shift is the registry's.
    /// </summary>
    [Fact]
    public void Only_Ctrl_Shift_Left_and_Right_are_the_registrys_on_the_slice_row()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        OnSta(() =>
        {
            var freq = new FrequencyDisplay();
            Assert.Null(System.Windows.PresentationSource.FromVisual(freq));
            var steps = new List<(bool, int)>();
            var commands = WithRadio(steps, () => freq.DisplayBox);
            foreach (var key in new[] { Keys.Left, Keys.Right })
            {
                foreach (var mods in new[] { Keys.None, Keys.Shift, Keys.Control, Keys.Alt })
                {
                    Assert.Null(commands.Lookup(key | mods));
                    Assert.False(commands.DoCommand(key | mods, fromDialog: false));
                }
            }
            Assert.Empty(steps);
            Assert.True(commands.DoCommand(Keys.Right | CtrlShift, fromDialog: false));   // the control
            Assert.Equal(new[] { (false, 1) }, steps);
        });
    }

    /// <summary>
    /// The give-back is for the arrow chords, not the commands, as with the
    /// tuning four (#703 repair one): a slice audio command moved to a key of
    /// the operator's own still runs in a text box, and the tuning commands'
    /// own rule is unchanged.
    /// </summary>
    [Fact]
    public void The_text_give_back_is_for_arrow_chords_and_only_these_four_commands()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(TuningChordYield.IsSliceAudioChord(CommandValues.SliceVolumeUp));
        Assert.True(TuningChordYield.IsSliceAudioChord(CommandValues.SliceVolumeDown));
        Assert.True(TuningChordYield.IsSliceAudioChord(CommandValues.SlicePanLeft));
        Assert.True(TuningChordYield.IsSliceAudioChord(CommandValues.SlicePanRight));
        Assert.False(TuningChordYield.IsSliceAudioChord(CommandValues.BandUp));
        Assert.False(TuningChordYield.IsSliceAudioChord(CommandValues.TuneCoarseUp));

        foreach (var key in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
        {
            Assert.True(TuningChordYield.IsTextArrowChord(key | CtrlShift));
            Assert.True(TuningChordYield.IsTextArrowChord(key | Keys.Control));
            Assert.True(TuningChordYield.IsTextArrowChord(key | Keys.Shift));
            Assert.False(TuningChordYield.IsTextArrowChord(key | CtrlShift | Keys.Alt));
            Assert.False(TuningChordYield.IsTextArrowChord(key));
        }
        Assert.False(TuningChordYield.IsTextArrowChord(Keys.F8 | Keys.Control | Keys.Shift));
        Assert.False(TuningChordYield.IsTextArrowChord(Keys.PageUp | CtrlShift));
    }

    /// <summary>
    /// From source: the four commands run without DoCommand's generic no-radio
    /// guard (so they say the slice row's sentence), and the step lands on the
    /// Slice operations field's own code, AdjustGain and AdjustPan by
    /// GainIncrement and PanIncrement. FreqOutHandlers needs a live rig to
    /// step, so the bodies are read; the routing above is pressed.
    /// </summary>
    [Fact]
    public void The_commands_reach_the_Slice_operations_fields_own_code()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string keys = Read("JJFlexWpf", "KeyCommands.cs");
        foreach (var (id, call) in new[]
        {
            ("SliceVolumeUp", "SliceAudioFromCommand(volume: true, direction: 1)"),
            ("SliceVolumeDown", "SliceAudioFromCommand(volume: true, direction: -1)"),
            ("SlicePanLeft", "SliceAudioFromCommand(volume: false, direction: -1)"),
            ("SlicePanRight", "SliceAudioFromCommand(volume: false, direction: 1)"),
        })
        {
            int at = keys.IndexOf("new(CommandValues." + id + ", KeyTypes.Command, () => " + call, StringComparison.Ordinal);
            Assert.True(at > 0, id + " does not run " + call);
            int end = keys.IndexOf("new(CommandValues.", at + 1, StringComparison.Ordinal);
            Assert.Contains("RunsWithoutRadio = true", keys.Substring(at, end - at), StringComparison.Ordinal);
        }
        string route = keys.Substring(keys.IndexOf("private void SliceAudioFromCommand(", StringComparison.Ordinal), 900);
        Assert.Contains("connect.command_needs_radio", route, StringComparison.Ordinal);
        Assert.Contains("if (volume) handlers?.StepActiveSliceVolume(direction);", route, StringComparison.Ordinal);
        Assert.Contains("else handlers?.StepActiveSlicePan(direction);", route, StringComparison.Ordinal);

        string handlers = Read("JJFlexWpf", "FreqOutHandlers.cs");
        string volume = handlers.Substring(handlers.IndexOf("public void StepActiveSliceVolume(int direction)", StringComparison.Ordinal), 400);
        Assert.Contains("AdjustGain(vfo, direction > 0 ? FlexBase.GainIncrement : -FlexBase.GainIncrement);", volume, StringComparison.Ordinal);
        Assert.Contains("int vfo = Rig.RXVFO;", volume, StringComparison.Ordinal);
        string pan = handlers.Substring(handlers.IndexOf("public void StepActiveSlicePan(int direction)", StringComparison.Ordinal), 400);
        Assert.Contains("AdjustPan(vfo, direction > 0 ? FlexBase.PanIncrement : -FlexBase.PanIncrement);", pan, StringComparison.Ordinal);
        Assert.Contains("int vfo = Rig.RXVFO;", pan, StringComparison.Ordinal);

        // Positive control: the Slice operations field runs the same two calls.
        string ops = handlers.Substring(handlers.IndexOf("public void AdjustSliceOps(", StringComparison.Ordinal), 4000);
        Assert.Contains("AdjustGain(vfo, key == Key.Up ? FlexBase.GainIncrement : -FlexBase.GainIncrement);", ops, StringComparison.Ordinal);
        Assert.Contains("AdjustPan(vfo, FlexBase.PanIncrement);", ops, StringComparison.Ordinal);
    }

    private static void AssertBound(KeyCommands commands, Keys key, CommandValues id)
    {
        var entry = commands.Lookup(key);
        Assert.NotNull(entry);
        Assert.Equal(id, entry!.KeyDef.Id);
        Assert.Equal(KeyScope.Radio, entry.Scope);
    }

    private static KeyCommands WithRadio(List<(bool, int)> steps, Func<System.Windows.DependencyObject?> focus)
    {
        var rig = (FlexBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(FlexBase));
        return new KeyCommands(new KeyCommandContext { GetRigControl = () => rig }, setDefault: true)
        {
            TuningFocusProbe = focus,
            SliceAudioStepProbe = (v, d) => steps.Add((v, d)),
        };
    }

    private static string? SpokenAfter(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        return first == marker ? null : first;
    }

    private static void OnSta(Action body)
    {
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The control test did not finish.");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, Path.Combine(parts))).Replace("\r\n", "\n");
    }
}
