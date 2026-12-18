using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The Frequency field at rest (#1429, design 4.1 and 4.2): Left and Right
/// walk all nine digit places, blank leading ones included, and carry on into
/// the neighbouring fields; Home and End go to the first and last place and,
/// pressed there, on to the first and last field, after the field's handler
/// has had its turn; F2 lands on the place last worked on, which a connect
/// resets to the 1 kHz place, and names it.
/// </summary>
/// <remarks>
/// Windowless, proved: the test thread is MTA, and the slice row is a
/// <see cref="FrequencyDisplay"/> built on a private STA thread and never
/// hosted (no presentation source). Keys go to the display's own
/// <c>RouteKey</c>, carrying a presentation source that shows nothing. Speech
/// is read back from the recent-message history after a marker, render off.
/// Serial with the other speech-reading classes (the TuneDoors collection).
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyFieldAtRestTests : IDisposable
{
    private static readonly MethodInfo RouteKey = typeof(FrequencyDisplay).GetMethod("RouteKey", BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("FrequencyDisplay has no RouteKey");

    private readonly VerbosityLevel _verbosityWas;

    public FrequencyFieldAtRestTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    // ---- The walk ----

    [Fact]
    public void Left_walks_onto_the_blank_leading_places_and_then_out_of_the_field()
    {
        OnSta(() =>
        {
            var row = Row("7.150.000");
            Put(row, "Freq", 3);
            Press(row, Key.Left);
            Assert.Equal(("Freq", 2), Where(row));
            Press(row, Key.Left);
            Assert.Equal(("Freq", 1), Where(row));
            Press(row, Key.Left);
            Assert.Equal("SliceOps", Where(row).Field);
        });
    }

    [Fact]
    public void Right_steps_over_a_separator_and_walks_out_from_the_last_place()
    {
        OnSta(() =>
        {
            var row = Row("7.150.000");
            Put(row, "Freq", 7);
            Press(row, Key.Right);
            Assert.Equal(("Freq", 9), Where(row));
            Put(row, "Freq", 11);
            Press(row, Key.Right);
            Assert.Equal("SMeter", Where(row).Field);
        });
    }

    [Fact]
    public void A_walk_into_the_field_lands_on_the_edge_place_it_walked_onto()
    {
        OnSta(() =>
        {
            var row = Row("7.150.000");
            Put(row, "SliceOps", 0);
            Press(row, Key.Right);
            Assert.Equal(("Freq", 1), Where(row));
            Put(row, "SMeter", 0);
            Press(row, Key.Left);
            Assert.Equal(("Freq", 11), Where(row));
        });
    }

    [Fact]
    public void A_blank_place_is_read_as_zero_with_its_own_name()
    {
        OnSta(() =>
        {
            var row = Row("7.150.000");
            Put(row, "Freq", 3);
            var said = Said(() => Press(row, Key.Left));
            Assert.Equal(new[] { Lexicon.Get("settings.home.digit_and_step", ("digit", '0'), ("step", "10 megahertz")) }, said);
            said = Said(() => Press(row, Key.Left));
            Assert.Equal(new[] { Lexicon.Get("settings.home.digit_and_step", ("digit", '0'), ("step", "100 megahertz")) }, said);
            Put(row, "Freq", 5);
            said = Said(() => Press(row, Key.Left));   // control: a written place says its own digit
            Assert.Equal(new[] { Lexicon.Get("settings.home.digit_and_step", ("digit", '7'), ("step", "1 megahertz")) }, said);
        });
    }

    // ---- Home and End ----

    [Fact]
    public void Home_goes_to_the_first_place_and_pressed_there_to_the_first_field()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "Freq", 6);
            Press(row, Key.Home);
            Assert.Equal(("Freq", 1), Where(row));
            Press(row, Key.Home);
            Assert.Equal("Slice", Where(row).Field);
        });
    }

    [Fact]
    public void End_goes_to_the_last_place_and_pressed_there_to_the_last_field()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "Freq", 6);
            Press(row, Key.End);
            Assert.Equal(("Freq", 11), Where(row));
            Press(row, Key.End);
            Assert.Equal("SMeter", Where(row).Field);
        });
    }

    [Fact]
    public void End_is_offered_to_the_fields_handler_first_as_Home_is()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            var offered = new List<Key>();
            row.FieldKeyDown += (field, e) => { offered.Add(e.Key); e.Handled = true; };
            Put(row, "Freq", 6);
            Press(row, Key.End);
            Press(row, Key.Home);
            Assert.Equal(new[] { Key.End, Key.Home }, offered);
            Assert.Equal(("Freq", 6), Where(row));
        });
    }

    /// <summary>
    /// Plain Left and Right are offered to the Frequency field's handler
    /// first (a field cleared for entry refuses them, step 4), and only that
    /// field's: on any other field they navigate as ever.
    /// </summary>
    [Fact]
    public void Plain_Left_and_Right_are_offered_to_the_Frequency_field_first_and_to_no_other()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            var offered = new List<(string, Key)>();
            row.FieldKeyDown += (field, e) => { offered.Add((field.Key, e.Key)); e.Handled = field.Key == "Freq"; };
            Put(row, "Freq", 6);
            Press(row, Key.Left);
            Press(row, Key.Right);
            Assert.Equal(new[] { ("Freq", Key.Left), ("Freq", Key.Right) }, offered);
            Assert.Equal(("Freq", 6), Where(row));          // claimed, so not moved
            Put(row, "SMeter", 0);
            Press(row, Key.Left);
            Assert.Equal(2, offered.Count);                  // another field is not asked
            Assert.Equal(("Freq", 11), Where(row));
        });
    }

    // ---- The place last worked on ----

    [Fact]
    public void F2_lands_on_the_1_kHz_place_before_anything_has_been_worked_on()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "SMeter", 0);
            row.FocusFrequencyField();
            Assert.Equal(("Freq", FrequencyFieldPlaces.KilohertzPlace), Where(row));
        });
    }

    [Fact]
    public void F2_lands_on_the_place_last_worked_on_however_the_cursor_came_to_rest_there()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "Freq", 3);
            Press(row, Key.Left);                      // to the 10 MHz place by an arrow
            Press(row, Key.Left);
            Press(row, Key.Left);                      // and out of the field
            Assert.Equal("SliceOps", Where(row).Field);
            row.FocusFrequencyField();
            Assert.Equal(("Freq", 1), Where(row));

            Put(row, "Freq", 10);                       // the caret set straight onto a place, as a routing press would
            Put(row, "SMeter", 0);
            row.Write("Freq", "14.196.000");            // a frequency update does not move the memory
            row.Display();
            row.FocusFrequencyField();
            Assert.Equal(("Freq", 10), Where(row));
        });
    }

    [Fact]
    public void A_connect_puts_the_place_back_to_1_kHz()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "Freq", 2);
            Assert.Equal(2, row.RememberedFrequencyPlace);
            row.ResetFrequencyPlace();
            Assert.Equal(FrequencyFieldPlaces.KilohertzPlace, row.RememberedFrequencyPlace);
            row.Write("Freq", "14.200.000");             // the connect rebuilds the row with the caret still on a place;
            row.Display();                              // putting it back is not the operator resting there
            Assert.Equal(FrequencyFieldPlaces.KilohertzPlace, row.RememberedFrequencyPlace);
            row.FocusFrequencyField();
            Assert.Equal(("Freq", FrequencyFieldPlaces.KilohertzPlace), Where(row));
        });
    }

    [Fact]
    public void F2_names_the_place_at_every_verbosity()
    {
        Assert.Equal("Home, frequency, 1 kilohertz",
            FrequencyDisplay.DestinationAnnouncement(chatty: false, "frequency", "14.195.000", "1 kilohertz"));
        Assert.Equal("JJ Flexible Home, frequency, 14.195.000, 100 megahertz",
            FrequencyDisplay.DestinationAnnouncement(chatty: true, "frequency", "14.195.000", "100 megahertz"));
        // control: another field's arrival names no place
        Assert.Equal("Home, slice", FrequencyDisplay.DestinationAnnouncement(chatty: false, "slice", "14.195.000", null));
    }

    [Fact]
    public void F2_says_the_place_it_landed_on()
    {
        OnSta(() =>
        {
            var row = Row("14.195.000");
            Put(row, "Freq", 2);
            Put(row, "SMeter", 0);
            var said = Said(() => row.FocusFrequencyField());
            Assert.Equal(new[] { "Home, frequency, 10 megahertz" }, said);
        });
    }

    // ---- Helpers ----

    private static FrequencyDisplay Row(string freq)
    {
        var row = new FrequencyDisplay();
        Assert.Null(PresentationSource.FromVisual(row));
        row.Populate(new[]
        {
            new FrequencyDisplay.DisplayField("Slice", 1, "", "") { Label = "Slice" },
            new FrequencyDisplay.DisplayField("SliceOps", 3, "", "") { Label = "Slice operations" },
            new FrequencyDisplay.DisplayField("Freq", 12, "", "") { Label = "Frequency", MarkWidth = 1 },
            new FrequencyDisplay.DisplayField("SMeter", 4, " ", "") { Label = "S Meter" },
        });
        row.Write("Slice", "A");
        row.Write("SliceOps", "A");
        row.Write("Freq", freq);
        row.Write("SMeter", "S9");
        row.Display();
        return row;
    }

    private static void Put(FrequencyDisplay row, string field, int offset) =>
        row.SelectionStart = row.GetFieldPosition(field) + offset;

    private static (string Field, int Offset) Where(FrequencyDisplay row)
    {
        var field = row.GetFocusedField();
        Assert.NotNull(field);
        return (field!.Key, row.SelectionStart - row.GetFieldPosition(field.Key));
    }

    private static void Press(FrequencyDisplay row, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, new NoSource(), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        RouteKey.Invoke(row, new object[] { e });
    }

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static void OnSta(Action body)
    {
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

    /// <summary>A presentation source for a key event only: it shows nothing and hosts nothing.</summary>
    private sealed class NoSource : PresentationSource
    {
        protected override System.Windows.Media.CompositionTarget GetCompositionTargetCore() => null!;
        public override System.Windows.Media.Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
    }
}
