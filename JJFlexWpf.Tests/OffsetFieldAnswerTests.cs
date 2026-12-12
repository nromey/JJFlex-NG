using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Home's Offset field answers every key it takes (#1288 repair 7, from
/// Codex's words round, section 1): a sixth digit says the first five are
/// kept; a size or direction the app could not hand to the radio says so;
/// Enter with nothing typed asks for the size. Each is said as the field's
/// other Offset lines are, at Terse.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread, a <see cref="FreqOutHandlers"/> built as
/// an uninitialized object, and an unconnected <see cref="FlexBase"/>, whose
/// offset setters return null (no slice): exactly the write refused before it
/// is queued. Keys go through <see cref="FreqOutHandlers.OffsetEntryKey"/>,
/// the field's own key method, so no key event and no window is needed. Speech
/// is read back from the recent-message history after a marker. Serial with
/// the other speech-reading classes (the TuneDoors collection).
/// </remarks>
[Collection("TuneDoors")]
public sealed class OffsetFieldAnswerTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static readonly FieldInfo Buffer = typeof(FreqOutHandlers).GetField("_offsetSizeBuffer", Any)!;

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly FreqOutHandlers _handlers = (FreqOutHandlers)RuntimeHelpers.GetUninitializedObject(typeof(FreqOutHandlers));
    private readonly VerbosityLevel _verbosityWas;
    private bool _registryBound;

    public OffsetFieldAnswerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        Buffer.SetValue(_handlers, "");
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        try { _rig.Dispose(); } catch { }
    }

    private string Typed => (string)Buffer.GetValue(_handlers)!;

    private bool Press(Key key, char ch = '\0', ModifierKeys mods = ModifierKeys.None) =>
        _handlers.OffsetEntryKey(_rig, key, ch, mods, () => _registryBound, null);

    private bool Digit(char d) => Press(Key.D0 + (d - '0'), d);

    private void Type(string digits) { foreach (char d in digits) Assert.True(Digit(d)); }

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static string Refused => Lexicon.Get("settings.offset.size_refused", ("max", FlexBase.MaxRepeaterOffsetKHz));

    // ---- A sixth digit ----

    [Fact]
    public void A_sixth_digit_says_the_five_are_kept_and_they_are()
    {
        Type("60000");
        var said = Said(() => Assert.True(Digit('0')));
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_digit_limit") }, said);
        Assert.NotEqual(Refused, said.Single());
        Assert.Equal("60000", Typed);
    }

    [Fact]
    public void An_invalid_commit_still_says_the_size_refusal_and_clears_the_entry()
    {
        Type("000");
        Assert.Equal(new[] { Refused }, Said(() => Assert.True(Press(Key.Enter))));
        Assert.Equal("", Typed);
    }

    // ---- A write refused before it is queued ----

    [Fact]
    public void Enter_with_a_size_the_app_cannot_hand_over_says_so_and_drops_the_entry()
    {
        Type("600");
        Assert.Equal(new[] { Lexicon.Get("settings.offset.write_unavailable") }, Said(() => Assert.True(Press(Key.Enter))));
        Assert.Equal("", Typed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("600")]
    public void A_direction_the_app_cannot_hand_over_says_so_and_drops_the_entry(string typed)
    {
        Type(typed);
        Assert.Equal(new[] { Lexicon.Get("settings.offset.write_unavailable") }, Said(() => Assert.True(Press(Key.OemPlus, '+'))));
        Assert.Equal("", Typed);
    }

    // ---- Enter with nothing typed ----

    [Fact]
    public void Enter_with_nothing_typed_asks_for_the_size()
    {
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") }, Said(() => Assert.True(Press(Key.Enter))));
        Assert.Equal("", Typed);
    }

    [Fact]
    public void Enter_with_nothing_typed_yields_to_a_binding_and_to_a_chord()
    {
        _registryBound = true;                                                     // the operator bound Enter
        Assert.Empty(Said(() => Assert.False(Press(Key.Enter))));
        _registryBound = false;
        Assert.Empty(Said(() => Assert.False(Press(Key.Enter, mods: ModifierKeys.Control))));
    }

    // ---- The tier: as the field's other Offset lines ----

    [Fact]
    public void The_new_answers_are_said_at_Terse_as_the_cancel_receipt_is()
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;             // what Off is
        Type("600");
        Assert.Empty(Said(() => Assert.True(Press(Key.Escape))));                  // control: the field's own receipt
        Assert.Equal("", Typed);
        Type("60000");
        Assert.Empty(Said(() => Assert.True(Digit('0'))));
        Assert.Equal("60000", Typed);
        Assert.Empty(Said(() => Assert.True(Press(Key.Enter))));                   // write unavailable
        Assert.Empty(Said(() => Assert.True(Press(Key.Enter))));                   // nothing typed
        Assert.Empty(Said(() => Assert.True(Press(Key.OemPlus, '+'))));            // write unavailable

        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        Type("600");
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_cancelled") }, Said(() => Assert.True(Press(Key.Escape))));
        Assert.Single(Said(() => Assert.True(Press(Key.Enter))));
    }
}
