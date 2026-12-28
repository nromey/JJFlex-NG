using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The Home slice row wired as the window wires it, without a window: a real
/// <see cref="FrequencyDisplay"/>, never hosted, and the real
/// <see cref="FreqOutHandlers"/> attached through the window's own
/// <c>EnsureFreqOutHandlers</c>, so a key goes display (its PreviewKeyDown), then
/// <c>FreqOut_FieldKeyDown</c>, then the field's handler, exactly as in the
/// app (#1429, repair round 1).
/// </summary>
/// <remarks>
/// <para>
/// <b>Windowless.</b> Built on the caller's private STA thread
/// (<see cref="OnSta"/>), with no presentation source. The window is an
/// uninitialized object holding only the row, a radio and this thread's
/// dispatcher; the radio is an uninitialized <see cref="FlexBase"/>, so no
/// connection exists and nothing is sent anywhere: frequency writes go to
/// <see cref="Sent"/>.
/// </para>
/// <para>
/// The field list is the production one less fields these tests never touch,
/// in the production order around Frequency (Slice, Slice operations,
/// Frequency, S Meter, Volume).
/// </para>
/// </remarks>
internal sealed class FrequencyRowRig
{
    // The display's own key entry point, the PreviewKeyDown handler: it routes
    // the key and raises FieldLeft when the caret ends on another field.
    private static readonly MethodInfo PreviewKeyDown = typeof(FrequencyDisplay).GetMethod("DisplayBox_PreviewKeyDown", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("FrequencyDisplay has no DisplayBox_PreviewKeyDown");

    public readonly FrequencyDisplay Row;
    public readonly MainWindow Window;
    public readonly FreqOutHandlers Handlers;
    public readonly FlexBase Rig;
    /// <summary>Every frequency write, admitted or not.</summary>
    public readonly List<ulong> Sent = new();

    /// <summary>When set, every frequency write is refused for this cause, as a locked slice refuses it.</summary>
    public FlexBase.TuneRefusal? RefuseTunes;
    public ulong RadioHz;

    public FrequencyRowRig(ulong radioHz = 7_150_000)
    {
        RadioHz = radioHz;
        Row = new FrequencyDisplay();
        Assert.Null(PresentationSource.FromVisual(Row));
        Row.Populate(new[]
        {
            new FrequencyDisplay.DisplayField("Slice", 1, "", "") { Label = "Slice" },
            new FrequencyDisplay.DisplayField("SliceOps", 3, "", "") { Label = "Slice operations" },
            new FrequencyDisplay.DisplayField("Freq", 12, "", "") { Label = "Frequency", MarkWidth = 1 },
            new FrequencyDisplay.DisplayField("SMeter", 4, " ", "") { Label = "S Meter" },
            new FrequencyDisplay.DisplayField("Volume", 3, " ", "") { Label = "Volume" },
        });
        Row.Write("Slice", "A");
        Row.Write("SliceOps", "A");
        Row.Write("SMeter", "S9");
        Row.Write("Volume", "50");

        Window = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(DispatcherObject).GetField("_dispatcher", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(Window, Dispatcher.CurrentDispatcher);
        Window.FreqOut = Row;
        Rig = (FlexBase)RuntimeHelpers.GetUninitializedObject(typeof(FlexBase));
        // Reads as connected, so a typed change holds across its keys; there
        // is still no radio behind it, and nothing is ever sent to one.
        SetRigField("_IsConnected", true);
        Window.RigControl = Rig;
        typeof(MainWindow).GetMethod("EnsureFreqOutHandlers", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(Window, null);
        Handlers = Window.FreqHandlers!;
        Handlers.GetRXFrequency = () => RadioHz;
        Handlers.SetRXFrequency = hz =>
        {
            Sent.Add(hz);
            // As the rig's own setter does: say on this thread whether the set
            // was admitted, and why not (FlexBase.VirtualRXFrequency).
            SetRigStatic("t_tuneAdmitted", (bool?)(RefuseTunes == null));
            SetRigStatic("t_tuneRefusal", RefuseTunes ?? FlexBase.TuneRefusal.None);
            if (RefuseTunes == null) RadioHz = hz;
        };
        Handlers.FormatFreq = FormatDial;
        // T shows the transmit frequency, as the app wires it (ApplicationEvents).
        Handlers.GetShowXmitFrequency = () => Rig.ShowingXmitFrequency;
        Handlers.SetShowXmitFrequency = v => Rig.ShowingXmitFrequency = v;
        ShowRadio();
    }

    /// <summary>
    /// Give the stand-in radio <paramref name="count"/> slices (uninitialized
    /// FlexLib objects, never connected), receive and transmit on the first.
    /// </summary>
    public List<Flex.Smoothlake.FlexLib.Slice> GiveSlices(int count)
    {
        var slices = new List<Flex.Smoothlake.FlexLib.Slice>();
        for (int i = 0; i < count; i++)
            slices.Add((Flex.Smoothlake.FlexLib.Slice)RuntimeHelpers.GetUninitializedObject(typeof(Flex.Smoothlake.FlexLib.Slice)));
        SetRigField("mySlices", slices);
        SetRigField("_RXVFO", 0);
        SetRigField("_TXVFO", 0);
        return slices;
    }

    private static void SetRigStatic(string name, object? value) =>
        (typeof(FlexBase).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("FlexBase has no static " + name)).SetValue(null, value);

    /// <summary>Set one of the stand-in radio's private fields (its connection flag, its slice).</summary>
    public void SetRigField(string name, object value) =>
        (typeof(FlexBase).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("FlexBase has no field " + name)).SetValue(Rig, value);

    /// <summary>The dial as the app shows it, right-aligned in the field: 7.150.000.</summary>
    public static string FormatDial(string hzText)
    {
        ulong hz = ulong.Parse(hzText);
        string s = (hz / 1_000_000).ToString() + "." + (hz / 1000 % 1000).ToString("000") + "." + (hz % 1000).ToString("000");
        return s.PadLeft(FrequencyFieldPlaces.FieldWidth);
    }

    /// <summary>Show the radio's frequency in the field, as a poll does.</summary>
    public void ShowRadio()
    {
        Row.Write("Freq", FormatDial(RadioHz.ToString()));
        Row.Display();
    }

    public void Put(string field, int offset) => Row.SelectionStart = Row.GetFieldPosition(field) + offset;

    public (string Field, int Offset) Where
    {
        get
        {
            var at = Row.GetFocusedField();
            Assert.NotNull(at);
            return (at!.Key, Row.SelectionStart - Row.GetFieldPosition(at.Key));
        }
    }

    /// <summary>A key down with no window behind it, for a handler called directly.</summary>
    public static KeyEventArgs KeyDown(Key key) =>
        new(Keyboard.PrimaryDevice, new NoSource(), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };

    public void Press(Key key, bool repeat = false)
    {
        var e = KeyDown(key);
        if (repeat)
            typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(e, true);
        PreviewKeyDown.Invoke(Row, new object[] { Row, e });
    }

    /// <summary>
    /// A key down routed to the Frequency row's text box as the input system
    /// routes it: tunnelling from the row down, every PreviewKeyDown handler on
    /// the way. <paramref name="takenEarlier"/> marks it handled first, as the
    /// main window's hooks and the command registry do before the row sees it.
    /// </summary>
    public void Route(Key key, bool takenEarlier = false)
    {
        var box = (System.Windows.Controls.TextBox)(typeof(FrequencyDisplay).GetField("DisplayBox", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("FrequencyDisplay has no DisplayBox")).GetValue(Row)!;
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
            Handled = takenEarlier,
        };
        box.RaiseEvent(e);
    }

    /// <summary>The typed change the handler holds, or null before the first.</summary>
    public FrequencyFieldEntry? Entry =>
        (FrequencyFieldEntry?)typeof(FreqOutHandlers).GetField("_entry", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(Handlers);

    /// <summary>What the screen reader was handed while <paramref name="act"/> ran, oldest first.</summary>
    public static List<string> Said(Action act)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        act();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    /// <summary>Run <paramref name="body"/> on a private STA thread that hosts nothing.</summary>
    public static void OnSta(Action body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The control test did not finish.");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>A presentation source for a key event only: it shows nothing and hosts nothing.</summary>
    private sealed class NoSource : PresentationSource
    {
        protected override System.Windows.Media.CompositionTarget GetCompositionTargetCore() => null!;
        public override System.Windows.Media.Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
    }
}
