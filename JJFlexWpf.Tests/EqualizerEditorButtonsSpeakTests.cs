using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Add band and Remove band in the equaliser editor say what they did, once, and
/// the button keeps the keyboard (#1314).
/// </summary>
/// <remarks>
/// <b>Builds the real window, so it runs only through tools/deskrun.</b> The editor is
/// the detached one: no radio, and nothing is applied to any sound. Speech is handed
/// over and never rendered.
/// </remarks>
public sealed class EqualizerEditorButtonsSpeakTests
{
    [Fact]
    public void Each_press_is_answered_once_and_the_button_keeps_the_keyboard() => InTheEditor((dialog, model) =>
    {
        var add = ButtonCalled(dialog, "audio.eq.editor.add_band");
        var remove = ButtonCalled(dialog, "audio.eq.editor.remove_band");

        string[] added = Press(add);
        Assert.Equal(Lexicon.Get("audio.eq.band_added", ("band", ParametricEqEditorModel.BandRow(model.Setting.Bands[0], 0))), Assert.Single(added));
        Assert.True(add.IsFocused, "the list was rebuilt and the Add button lost the keyboard");
        Assert.Equal(added[0], Status(dialog));

        string row = ParametricEqEditorModel.BandRow(model.Setting.Bands[0], 0);
        Assert.Equal(Lexicon.Get("audio.eq.band_removed", ("band", row)), Assert.Single(Press(remove)));
        Assert.True(remove.IsFocused, "the list was rebuilt and the Remove button lost the keyboard");

        Assert.Equal(Lexicon.Get("audio.eq.no_bands"), Assert.Single(Press(remove)));
    });

    [Fact]
    public void Add_at_the_limit_says_the_limit() => InTheEditor((dialog, model) =>
    {
        var add = ButtonCalled(dialog, "audio.eq.editor.add_band");
        for (int i = 0; i < JJPortaudio.ParametricEq.MaxBands; i++) Assert.Single(Press(add));
        Assert.Equal(JJPortaudio.ParametricEq.MaxBands, model.Setting.Bands.Count);
        Assert.Equal(Lexicon.Get("audio.eq.band_limit", ("count", JJPortaudio.ParametricEq.MaxBands)), Assert.Single(Press(add)));
    });

    [Fact]
    public void Control_a_number_field_still_speaks_once() => InTheEditor((dialog, model) =>
    {
        Press(ButtonCalled(dialog, "audio.eq.editor.add_band"));
        var frequency = (ValueFieldControl)typeof(ParametricEqEditorDialog)
            .GetField("_frequency", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;
        double before = model.Setting.Bands[0].FrequencyHz;

        // What the arrow keys call.
        string[] said = SaidBy(() => typeof(ValueFieldControl)
            .GetMethod("AdjustValue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(frequency, new object[] { 50 }));

        Assert.NotEqual(before, model.Setting.Bands[0].FrequencyHz);
        Assert.Single(said);
    });

    private static void InTheEditor(Action<ParametricEqEditorDialog, ParametricEqEditorModel> body)
    {
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Exception? failed = null;
        UiThread.RunWithTimeout(() =>
        {
            var model = ParametricEqEditorModel.Detached(DenoiseDirection.Receive);
            var dialog = new ParametricEqEditorDialog(model, null, null);
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            try
            {
                Assert.True(realized.LoadedFired, "Loaded never fired, so the window was not realised and this proves nothing.");
                body(dialog, model);
            }
            catch (Exception ex) { failed = ex; }
            return true;
        }, TimeSpan.FromSeconds(30));
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    private static string[] Press(Button button)
    {
        button.Focus();
        return SaidBy(() => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)));
    }

    /// <summary>What <paramref name="act"/> handed to speech, oldest first.</summary>
    private static string[] SaidBy(Action act)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        act();
        UiThread.Drain();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToArray();
    }

    private static Button ButtonCalled(DependencyObject root, string key) =>
        Under(root).OfType<Button>().Single(b => Equals(b.Content, Lexicon.Get(key)));

    private static string Status(ParametricEqEditorDialog dialog) =>
        ((TextBlock)typeof(ParametricEqEditorDialog)
            .GetField("_status", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!).Text;

    private static System.Collections.Generic.IEnumerable<DependencyObject> Under(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => Under(c).Prepend(c));
}
