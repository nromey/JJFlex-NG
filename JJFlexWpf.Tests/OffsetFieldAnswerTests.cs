using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
/// other Offset lines are, at Terse. Repair 9: a held Enter sent as down/up
/// pairs answers once, and the digit limit interrupts as the digit echoes do.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread, a <see cref="FreqOutHandlers"/> built as
/// an uninitialized object, and an unconnected <see cref="FlexBase"/>, whose
/// offset setters return null (no slice): exactly the write refused before it
/// is queued. Keys go through <see cref="FreqOutHandlers.OffsetEntryKey"/>,
/// the field's own key method, so no key event and no window is needed. Speech
/// is read back from the recent-message history after a marker, or, where the
/// intent matters, from a transcript (render stays off). The Enter gate reads a
/// test clock. Serial with the other speech-reading classes (the TuneDoors
/// collection; the assembly also runs no two classes at once).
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
    private readonly Func<long> _clockWas;
    private long _now = 1_000_000;
    private string? _transcript;

    public OffsetFieldAnswerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        Buffer.SetValue(_handlers, "");
        _clockWas = FreqOutHandlers.OffsetPressClock;
        FreqOutHandlers.OffsetPressClock = () => _now;
    }

    public void Dispose()
    {
        FreqOutHandlers.OffsetPressClock = _clockWas;
        if (_transcript != null) OutputChannelRecorder.Configure(render: false, record: false);
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        try { _rig.Dispose(); } catch { }
    }

    private string Typed => (string)Buffer.GetValue(_handlers)!;

    private bool Press(Key key, char ch = '\0', ModifierKeys mods = ModifierKeys.None, bool repeat = false) =>
        _handlers.OffsetEntryKey(_rig, key, ch, mods, repeat, () => _registryBound, null);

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
        Assert.Empty(Said(() => Assert.False(Press(Key.Enter, mods: ModifierKeys.Shift))));   // repair 8, from Codex's check
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") },
            Said(() => Assert.True(Press(Key.Enter))));                            // control: bare Enter, unbound, still asks
    }

    // ---- Repair 8 ----

    /// <summary>A held Enter: the key-down commits the typed size and clears
    /// it; the auto-repeats that follow see an empty entry and must not ask
    /// for a size, which would follow (and, sharing the subject, could
    /// withdraw) the commit's own line. A fresh Enter still asks.</summary>
    [Fact]
    public void A_held_Enter_after_a_commit_does_not_ask_for_the_size()
    {
        Type("600");
        Assert.Equal(new[] { Lexicon.Get("settings.offset.write_unavailable") }, Said(() => Assert.True(Press(Key.Enter))));
        Assert.Equal("", Typed);
        Assert.Empty(Said(() => Assert.False(Press(Key.Enter, repeat: true))));
        Assert.Empty(Said(() => Assert.False(Press(Key.Enter, repeat: true))));
        _now += FreshPressGate.SameChordWindowMs + 1;                              // released; a while later
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") },
            Said(() => Assert.True(Press(Key.Enter))));                            // control: released, pressed again
    }

    /// <summary>A write the radio accepted says the ordinary Offset line,
    /// never the refusal (from Codex's check: every other test here has no
    /// slice, so only the null outcome was exercised).</summary>
    [Theory]
    [InlineData(FlexBase.OffsetDirections.off, 0, "settings.offset.off")]
    [InlineData(FlexBase.OffsetDirections.off, 600, "settings.offset.size_set_simplex")]
    [InlineData(FlexBase.OffsetDirections.plus, 600, "settings.offset.set")]
    public void A_write_handed_over_says_the_ordinary_line(FlexBase.OffsetDirections direction, int sizeKHz, string key)
    {
        var outcome = new RepeaterOffsetOutcome(direction, sizeKHz, false, false);
        string said = FreqOutHandlers.OffsetOutcomeSentence(outcome);
        Assert.Equal(FlexBase.RepeaterOffsetWords(outcome, AccessibilityConfig.Current.RepeaterOffsetSpokenIn,
            ScreenReaderOutput.CurrentVerbosity), said);
        Assert.NotEqual(Lexicon.Get("settings.offset.write_unavailable"), said);
        if (key == "settings.offset.off") Assert.Equal(Lexicon.Get(key, ScreenReaderOutput.CurrentVerbosity), said);
        Assert.Equal(Lexicon.Get("settings.offset.write_unavailable"), FreqOutHandlers.OffsetOutcomeSentence(null));   // control
    }

    // ---- Repair 9: a held Enter sent as down/up pairs ----

    /// <summary>The shape measured under JAWS on a key it scripts: the first
    /// pair at the keyboard's repeat delay, the rest about 250 ms apart, none
    /// flagged a repeat (from the 8600 bench, 2026-12-12: seven pairs in 2 s
    /// said the size prompt six or seven times).</summary>
    private void PairsOfAHeldEnter(int pairs = 7)
    {
        for (int i = 0; i < pairs; i++)
        {
            _now += i == 0 ? 512 : 250;
            Assert.Empty(Said(() => Assert.True(Press(Key.Enter))));
        }
    }

    [Fact]
    public void A_held_Enter_sent_as_pairs_after_a_commit_says_the_commit_and_nothing_more()
    {
        Type("600");
        Assert.Equal(new[] { Lexicon.Get("settings.offset.write_unavailable") }, Said(() => Assert.True(Press(Key.Enter))));
        PairsOfAHeldEnter();
        _now += FreshPressGate.SameChordWindowMs + 1;                              // released; a deliberate Enter later
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") },
            Said(() => Assert.True(Press(Key.Enter))));                            // control: still asked
    }

    [Fact]
    public void A_held_Enter_sent_as_pairs_with_nothing_typed_asks_once()
    {
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") }, Said(() => Assert.True(Press(Key.Enter))));
        PairsOfAHeldEnter();
        _now += FreshPressGate.SameChordWindowMs + 1;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") },
            Said(() => Assert.True(Press(Key.Enter))));                            // control: still asked
    }

    /// <summary>The window is the door gate's, renewed by each press inside it:
    /// an Enter just inside it is more of the press; just past it, a new one.</summary>
    [Fact]
    public void An_Enter_inside_the_gate_window_is_more_of_the_press_and_past_it_is_new()
    {
        Assert.Single(Said(() => Assert.True(Press(Key.Enter))));
        _now += FreshPressGate.SameChordWindowMs - 1;
        Assert.Empty(Said(() => Assert.True(Press(Key.Enter))));
        _now += FreshPressGate.SameChordWindowMs;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") },
            Said(() => Assert.True(Press(Key.Enter))));
    }

    /// <summary>A reader's pairs never have another key between them, so an
    /// Enter after a digit and Escape, or after a direction, is a new press and
    /// is asked, however soon.</summary>
    [Fact]
    public void An_Enter_after_another_key_is_a_new_press()
    {
        Assert.Single(Said(() => Assert.True(Press(Key.Enter))));
        _now += 100;
        Type("3");
        _now += 100;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_cancelled") }, Said(() => Assert.True(Press(Key.Escape))));
        _now += 100;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") }, Said(() => Assert.True(Press(Key.Enter))));
        _now += 100;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.write_unavailable") }, Said(() => Assert.True(Press(Key.OemPlus, '+'))));
        _now += 100;
        Assert.Equal(new[] { Lexicon.Get("settings.offset.size_entry_required") }, Said(() => Assert.True(Press(Key.Enter))));
        _now += 100;
        Assert.Empty(Said(() => Assert.True(Press(Key.Enter))));                   // control: no key between, so more of it
    }

    // ---- Repair 9: the digit limit, when the sixth digit follows at once ----

    /// <summary>
    /// The limit sentence is the answer to the key just pressed, so it
    /// interrupts, as the digit echo it follows does; queued, it waited behind
    /// the fifth digit's echo, and the reader's cut of that echo for the same
    /// key withdrew it unspoken (8600 bench, 2026-12-12). Read from the
    /// transcript, which records the intent the arbiter was handed.
    /// </summary>
    [Fact]
    public void The_digit_limit_interrupts_as_the_digit_echoes_do()
    {
        Listen();
        Type("60000");
        Assert.True(Digit('0'));
        Assert.True(Press(Key.Escape));
        var said = Spoken();
        string limit = Lexicon.Get("settings.offset.size_digit_limit");
        Assert.Equal(new[] { true }, said.Where(s => s.Text == limit).Select(s => s.Interrupt));
        Assert.Equal(new[] { true, true, true, true, true }, said.Where(s => s.Text is "6" or "0").Select(s => s.Interrupt));   // control: the echoes
        Assert.Equal(new[] { false }, said.Where(s => s.Text == Lexicon.Get("settings.offset.size_cancelled")).Select(s => s.Interrupt));   // control: the field's other lines queue, as before
    }

    private void Listen()
    {
        _transcript = Path.Combine(Path.GetTempPath(), "jjflex-offset-field-answer-" + Guid.NewGuid().ToString("N") + ".jsonl");
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _transcript);
        Assert.False(OutputChannelRecorder.RenderEnabled, "Refusing: render is on");
    }

    private List<(string Text, bool Interrupt)> Spoken()
    {
        using var stream = new FileStream(_transcript!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech"
                        && !e.GetProperty("gated").GetBoolean() && !e.GetProperty("suppressed").GetBoolean())
            .Select(e => (e.GetProperty("text").GetString()!, e.GetProperty("interrupt").GetBoolean()))
            .ToList();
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
