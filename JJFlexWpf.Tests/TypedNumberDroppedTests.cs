using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A number half typed in a value field never joins the next one (#1574). On
/// the bench 3, Escape, 5 was taken as 35 in a transmit power field: an open
/// field group took the Escape and the 3 stayed waiting.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> The real field in the real panel, unhosted on a private
/// STA thread, and the main window's own key handler on an uninitialized
/// window. A key goes where the input system sends it: the window's handler,
/// then a tunnelling event through the panel to the field, handled or not.
/// </remarks>
public sealed class TypedNumberDroppedTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private sealed class Rig : IDisposable
    {
        public readonly ValueFieldControl Field = new();
        public readonly List<int> Written = new();
        public readonly ScreenFieldsPanel Panel = new();
        public readonly MainWindow Window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        public readonly PttSafetyController Ptt;
        private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });

        public Rig()
        {
            Lexicon.Load(Lexicon.Partitions);
            Field.Setup("TX Power", 0, 100, 1, 50);
            Field.ValueChanged += (_, v) => Written.Add(v);
            ((StackPanel)Panel.FindName("TxContent")).Children.Add(Field);
            ((Expander)Panel.FindName("TxExpander")).IsExpanded = true;
            Assert.Null(PresentationSource.FromVisual(Field));

            typeof(DispatcherObject).GetField("_dispatcher", Any)!.SetValue(Window, Dispatcher.CurrentDispatcher);
            Window.FreqOut = new FrequencyDisplay();
            Put("FieldsPanel", Panel);
            Ptt = new PttSafetyController(() => _rig, () => true, new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
            Put("_pttController", Ptt);
            Put("_radioPowerOn", true);
            Put("_pttHoldFilter", new PttHoldFilter());
            // The keyboard is in the field groups, as far as the window can ask.
            var flags = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
            typeof(UIElement).GetMethod("WriteFlag", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Panel, new[] { Enum.Parse(flags, "IsKeyboardFocusWithinCache"), true });
            Assert.True(Panel.IsKeyboardFocusWithin);
        }

        private void Put(string name, object value) => typeof(MainWindow).GetField(name, Any)!.SetValue(Window, value);

        /// <summary>A key on Home: the window's handler first, then down to the field.</summary>
        public KeyEventArgs Home(Key key)
        {
            var e = Args(key);
            typeof(MainWindow).GetMethod("MainWindow_PreviewKeyDown", Any)!.Invoke(Window, new object[] { Window, e });
            Field.RaiseEvent(e);
            return e;
        }

        /// <summary>A key in another window: down to the field, perhaps taken on the way.</summary>
        public KeyEventArgs Press(Key key, bool taken = false)
        {
            var e = Args(key);
            e.Handled = taken;
            Field.RaiseEvent(e);
            return e;
        }

        private static KeyEventArgs Args(Key key)
        {
            var e = FrequencyRowRig.KeyDown(key);
            e.RoutedEvent = Keyboard.PreviewKeyDownEvent;
            return e;
        }

        public void LoseFocus() => Field.RaiseEvent(
            new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, Field, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

        public string Name => AutomationProperties.GetName(Field);

        public void Dispose()
        {
            if (Ptt.IsTransmitting) Ptt.EscapeUnlock();
            Ptt.Dispose();
            _rig.Dispose();
            NoiseCaptureNarrator.StateChanged -= (Action)typeof(ScreenFieldsPanel)
                .GetMethod("UpdateCaptureButtonLabel", Any)!.CreateDelegate(typeof(Action), Panel);
        }
    }

    private static void Run(Action<Rig> body) => FrequencyRowRig.OnSta(() =>
    {
        using var rig = new Rig();
        body(rig);
    });

    [Fact]
    public void Escape_on_Home_cancels_the_number_and_the_next_one_starts_afresh() => Run(rig =>
    {
        rig.Home(Key.D3);
        var said = FrequencyRowRig.Said(() => rig.Home(Key.Escape));
        Assert.Contains(Lexicon.Get("audio.field.cancelled"), said);
        Assert.True(((Expander)rig.Panel.FindName("TxExpander")).IsExpanded, "the Escape that cancels a number closed the group too");
        Assert.Empty(rig.Written);
        rig.Home(Key.D5);
        rig.Home(Key.Enter);
        Assert.Equal(new[] { 5 }, rig.Written);
    });

    [Fact]
    public void With_no_number_waiting_Escape_closes_the_group_as_before() => Run(rig =>
    {
        Assert.True(rig.Home(Key.Escape).Handled);
        Assert.False(((Expander)rig.Panel.FindName("TxExpander")).IsExpanded);
    });

    [Fact]
    public void The_Escape_that_cancels_a_number_is_not_the_first_of_a_double_Escape() => Run(rig =>
    {
        int homes = 0;
        rig.Panel.EscapePressed += (_, _) => homes++;
        rig.Press(Key.D3);
        rig.Press(Key.Escape);
        Assert.Equal(0, homes);
        Assert.Equal(DateTime.MinValue, (DateTime)typeof(ScreenFieldsPanel).GetField("_lastEscapeTime", Any)!.GetValue(rig.Panel)!);
        rig.Press(Key.Escape);
        Assert.True(((Expander)rig.Panel.FindName("TxExpander")).IsExpanded, "a cancelled number and one Escape closed every group");
    });

    [Fact]
    public void Escape_while_transmitting_unkeys_first_and_drops_the_number_silently() => Run(rig =>
    {
        rig.Home(Key.D3);
        rig.Ptt.PttDown();
        Assert.True(rig.Ptt.IsTransmitting);
        var said = FrequencyRowRig.Said(() => rig.Home(Key.Escape));
        Assert.False(rig.Ptt.IsTransmitting);
        Assert.DoesNotContain(Lexicon.Get("audio.field.cancelled"), said);
        rig.Home(Key.D5);
        rig.Home(Key.Enter);
        Assert.Equal(new[] { 5 }, rig.Written);
    });

    [Theory]
    [InlineData(Key.Up)]
    [InlineData(Key.Down)]
    [InlineData(Key.PageUp)]
    [InlineData(Key.PageDown)]
    [InlineData(Key.Home)]
    [InlineData(Key.End)]
    [InlineData(Key.Tab)]
    [InlineData(Key.F1)]
    [InlineData(Key.M)]
    [InlineData(Key.Space)]
    public void A_key_that_is_no_part_of_a_number_drops_it(Key key) => Run(rig =>
    {
        foreach (bool home in new[] { true, false })
        {
            Func<Key, KeyEventArgs> press = home ? rig.Home : k => rig.Press(k);
            press(Key.D3);
            press(key);
            Assert.DoesNotContain("3", rig.Name.Replace(rig.Field.Value.ToString(), ""));
            rig.Written.Clear();
            press(Key.D5);
            press(Key.Enter);
            Assert.Equal(5, rig.Field.Value);
            rig.Field.Value = 50;
        }
    });

    [Fact]
    public void A_command_the_window_runs_finds_the_number_already_gone() => Run(rig =>
    {
        bool? waiting = null;
        rig.Window.DoCommandHandler = k =>
        {
            if (k != System.Windows.Forms.Keys.F2) return false;
            waiting = ValueFieldControl.ANumberIsWaiting;
            return true;
        };
        rig.Home(Key.D3);
        rig.Home(Key.F2);
        Assert.False(waiting);
    });

    [Fact]
    public void An_arrow_still_does_its_own_job_from_the_value_the_field_had() => Run(rig =>
    {
        rig.Press(Key.D3);
        rig.Press(Key.Up);
        Assert.Equal(new[] { 51 }, rig.Written);
    });

    /// <summary>Any window, not only Home: talk, a stopped message, a command.</summary>
    [Theory]
    [InlineData(Key.Escape)]
    [InlineData(Key.Space)]
    [InlineData(Key.J)]
    [InlineData(Key.D7)]
    public void A_key_something_took_before_the_field_drops_it_silently(Key key) => Run(rig =>
    {
        rig.Press(Key.D3);
        var said = FrequencyRowRig.Said(() => rig.Press(key, taken: true));
        Assert.Empty(said);
        Assert.Empty(rig.Written);
        Assert.Contains("50", rig.Name);
        rig.Press(Key.D5);
        rig.Press(Key.Enter);
        Assert.Equal(new[] { 5 }, rig.Written);
    });

    [Fact]
    public void Leaving_the_field_drops_it_silently_and_writes_nothing() => Run(rig =>
    {
        rig.Press(Key.D3);
        rig.Field.Value = 42;   // the radio's own report, taken while typing
        Assert.Empty(FrequencyRowRig.Said(rig.LoseFocus));
        Assert.Empty(rig.Written);
        Assert.Contains("42", rig.Name);
        rig.Press(Key.D5);
        rig.Press(Key.Enter);
        Assert.Equal(new[] { 5 }, rig.Written);
    });

    [Theory]
    [InlineData(Key.LeftShift)]
    [InlineData(Key.RightCtrl)]
    [InlineData(Key.LeftAlt)]
    [InlineData(Key.CapsLock)]
    [InlineData(Key.NumLock)]
    public void A_modifier_alone_leaves_the_number(Key key) => Run(rig =>
    {
        rig.Home(Key.D3);
        rig.Home(key);
        rig.Press(key, taken: true);
        rig.Home(Key.D5);
        rig.Home(Key.Enter);
        Assert.Equal(new[] { 35 }, rig.Written);
    });

    [Fact]
    public void Backspace_on_an_empty_number_stays_part_of_it() => Run(rig =>
    {
        rig.Home(Key.D3);
        rig.Home(Key.Back);
        rig.Home(Key.Back);
        rig.Home(Key.D5);
        rig.Home(Key.Enter);
        Assert.Equal(new[] { 5 }, rig.Written);
    });

    [Theory]
    [InlineData(Key.D5, ModifierKeys.None, true)]
    [InlineData(Key.NumPad5, ModifierKeys.None, true)]
    [InlineData(Key.OemPeriod, ModifierKeys.None, true)]
    [InlineData(Key.OemMinus, ModifierKeys.None, true)]
    [InlineData(Key.Enter, ModifierKeys.None, true)]
    [InlineData(Key.D5, ModifierKeys.Control, false)]
    [InlineData(Key.D5, ModifierKeys.Alt, false)]
    [InlineData(Key.Space, ModifierKeys.Control, false)]
    [InlineData(Key.LeftAlt, ModifierKeys.Alt, true)]
    [InlineData(Key.LeftCtrl, ModifierKeys.Control, true)]
    public void What_is_part_of_a_number(Key key, ModifierKeys mods, bool part) =>
        Assert.Equal(part, ValueFieldControl.PartOfANumber(key, mods));

    [Fact]
    public void Ctrl_Enter_in_the_audio_check_still_finishes_the_number() => Run(rig =>
    {
        rig.Press(Key.D3);
        Assert.True(rig.Field.CommitPendingEntry());
        Assert.Equal(new[] { 3 }, rig.Written);
    });
}
