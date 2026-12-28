using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Input;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// In a dialog the first Escape cancels a number half typed and the next one
/// closes (#1574). The dialog used to close on the first, saying nothing.
/// </summary>
/// <remarks>
/// <b>Builds real windows,</b> because the fault is in the order the key
/// travels: the dialog's own handler, then the field. Run it through
/// tools/deskrun. The rule itself is tested without a window in
/// <see cref="TypedNumberDroppedTests"/>.
/// </remarks>
public sealed class ValueFieldEscapeInDialogTests
{
    private static void Press(ValueFieldControl field, Key key)
    {
        var e = FrequencyRowRig.KeyDown(key);
        e.RoutedEvent = Keyboard.PreviewKeyDownEvent;
        field.RaiseEvent(e);
    }

    private static (bool Loaded, bool OpenAfterFirst, bool OpenAfterSecond, List<string> Said, bool Waiting) TwoEscapes(
        Func<(JJFlexDialog Dialog, ValueFieldControl Field)> build) => UiThread.RunWithTimeout(() =>
    {
        Lexicon.Load(Lexicon.Partitions);
        var (dialog, field) = build();
        using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
        field.IsEnabled = true;
        Press(field, Key.D3);
        var said = new List<string>(FrequencyRowRig.Said(() => Press(field, Key.Escape)));
        UiThread.Drain();
        bool first = dialog.IsVisible, waiting = ValueFieldControl.ANumberIsWaiting;
        Press(field, Key.Escape);
        UiThread.Drain();
        return (realized.LoadedFired, first, dialog.IsVisible, said, waiting);
    }, TimeSpan.FromSeconds(30));

    private static void Check((bool Loaded, bool OpenAfterFirst, bool OpenAfterSecond, List<string> Said, bool Waiting) outcome)
    {
        Assert.True(outcome.Loaded, "Loaded never fired, so this proves nothing.");
        Assert.True(outcome.OpenAfterFirst, "the Escape that cancels a number closed the dialog too");
        Assert.Contains(Lexicon.Get("audio.field.cancelled"), outcome.Said);
        Assert.False(outcome.Waiting);
        Assert.False(outcome.OpenAfterSecond, "with no number waiting, Escape did not close the dialog");
    }

    [Fact]
    public void In_a_plain_dialog() => Check(TwoEscapes(() =>
    {
        var field = new ValueFieldControl();
        field.Setup("Level", 0, 100, 1, 50);
        return (new JJFlexDialog { Title = "Test", Content = new StackPanel { Children = { field } } }, field);
    }));

    [Fact]
    public void In_the_Power_dialog() => Check(TwoEscapes(() =>
    {
        var dialog = new PowerDialog(null);
        var field = (ValueFieldControl)dialog.FindName("RfPowerField");
        field.Setup("Transmit power", 0, 100, 1, 50);
        return (dialog, field);
    }));
}
