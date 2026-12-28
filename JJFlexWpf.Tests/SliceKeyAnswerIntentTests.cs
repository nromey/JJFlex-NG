using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Windows.Input;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1049, the bench case: the answer to a slice key interrupts, as the slice
/// letters' always has. Queued, it was withdrawn with the sentence the key
/// press had just cut short: 8 of 18 presses said nothing on 2026-12-28.
/// Receiving only: while the radio transmits or tunes the keys queue as they
/// did, so no transmit warning is cut that was not cut before.
/// </summary>
/// <remarks>
/// Windowless, on <see cref="TuningDoorTargetTests.Station"/>: two slices, A
/// heard and B transmitting. What interrupts is read from the recorder's
/// transcript, which renders nothing.
/// </remarks>
public sealed class SliceKeyAnswerIntentTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly string _transcript = Path.Combine(Path.GetTempPath(), "jjflex-slicekeys-" + Guid.NewGuid().ToString("N") + ".jsonl");
    private readonly TuningDoorTargetTests.Station _s;
    private readonly VerbosityLevel _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;

    public SliceKeyAnswerIntentTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _s = new TuningDoorTargetTests.Station(split: true);
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(_s.Rig, new object[] { true });
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        SpeechStateReset.Now();
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _transcript);
    }

    public void Dispose()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        SpeechStateReset.Now();
        _s.Dispose();
        try { File.Delete(_transcript); } catch { }
    }

    private void Press(string field, Key key) => FrequencyRowRig.OnSta(() =>
    {
        var at = new FrequencyDisplay.DisplayField(field, 1, "", "") { Label = field };
        var e = FrequencyRowRig.KeyDown(key);
        switch (field)
        {
            case "Slice": _s.Tuning.AdjustSlice(at, e); break;
            case "SliceOps": _s.Tuning.AdjustSliceOps(at, e); break;
            default: _s.Tuning.AdjustMute(at, e); break;
        }
        Assert.True(e.Handled);
    });

    private (string Text, bool Interrupts)[] Said()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        return File.ReadAllLines(_transcript).Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech")
            .Select(e => (e.GetProperty("text").GetString()!, e.GetProperty("interrupt").GetBoolean())).ToArray();
    }

    public static readonly TheoryData<string, Key> TheKeys = new()
    {
        { "Slice", Key.Space }, { "Slice", Key.V }, { "Slice", Key.Down },
        { "Slice", Key.T }, { "Slice", Key.OemPlus }, { "Slice", Key.D1 }, { "Slice", Key.M },
        { "Slice", Key.PageDown }, { "Slice", Key.Home }, { "Slice", Key.PageUp },
        { "SliceOps", Key.PageDown }, { "SliceOps", Key.PageUp },
        { "Mute", Key.Space }, { "Mute", Key.M },
    };

    [Theory]
    [MemberData(nameof(TheKeys))]
    public void Receiving_the_answer_interrupts(string field, Key key)
    {
        Press(field, key);
        Assert.True(Assert.Single(Said()).Interrupts);
    }

    [Theory]
    [MemberData(nameof(TheKeys))]
    public void Transmitting_the_answer_waits_its_turn_as_before(string field, Key key)
    {
        typeof(Radio).GetField("_interlockState", Any)!.SetValue(_s.R.Radio, InterlockState.Transmitting);
        Press(field, key);
        Assert.False(Assert.Single(Said()).Interrupts);
    }

    [Theory]
    [MemberData(nameof(TheKeys))]
    public void Tuning_the_answer_waits_its_turn_as_before(string field, Key key)
    {
        typeof(FlexBase).GetField("_tuneOnQueued", Any)!.SetValue(_s.Rig, true);
        Press(field, key);
        Assert.False(Assert.Single(Said()).Interrupts);
    }

    /// <summary>
    /// A key of ours is admitted some time before the radio reports it, and the
    /// time-limit warnings can be said in between. None of these states shows in
    /// <see cref="FlexBase.TransmitKeyedOrInterlock"/>.
    /// </summary>
    [Theory]
    [InlineData("a key just admitted")]
    [InlineData("Morse waiting in the queue")]
    [InlineData("Morse just given to the radio")]
    [InlineData("a Morse character just reported sent")]
    public void About_to_transmit_the_answer_waits_its_turn_too(string state)
    {
        switch (state)
        {
            case "a key just admitted": Call("NoteTxKeyDownAdmitted"); break;
            case "Morse waiting in the queue": Set("_cwSendsWaiting", 1); break;
            case "Morse just given to the radio": Call("NoteCwSending"); break;
            default:
                Call("NoteCwGiven", 5);
                Set("_cwSendingTick", Environment.TickCount64 - Fresh + 200);
                Call("charSentHandler", 4);
                Assert.InRange(Environment.TickCount64 - (long)Get("_cwSendingTick"), 0, 199);
                break;
        }
        Assert.False(_s.Rig.TransmitKeyedOrInterlock);
        Press("Slice", Key.Down);
        Assert.False(Assert.Single(Said()).Interrupts);
    }

    [Theory]
    [InlineData("_txKeyAdmittedTick")]
    [InlineData("_cwSendingTick")]
    public void Once_that_is_over_the_answer_interrupts_again(string clock)
    {
        Set(clock, Environment.TickCount64 - Fresh - 1);
        Press("Slice", Key.Down);
        Assert.True(Assert.Single(Said()).Interrupts);
    }

    /// <summary>Another station's Morse, reported by the radio, is not ours.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_character_reported_with_nothing_of_ours_going_out_changes_nothing(bool oursWasSentAndIsOver)
    {
        if (oursWasSentAndIsOver)
        {
            Set("_cwSentThisConnection", true);
            Call("NoteCwGiven", 5);
            Set("_cwSendingTick", Environment.TickCount64 - Fresh - 1);
        }
        Call("charSentHandler", 4);
        Assert.False(_s.Rig.TransmittingOrAboutTo);
        Press("Slice", Key.Down);
        Assert.True(Assert.Single(Said()).Interrupts);
    }

    /// <summary>Reports nobody signs keep a message of ours going for as many characters as it had, and no longer.</summary>
    [Fact]
    public void Reports_keep_ours_going_no_longer_than_its_own_text()
    {
        Call("NoteCwGiven", 3);
        bool Kept()
        {
            long before = Environment.TickCount64 - Fresh + 500;
            Set("_cwSendingTick", before);
            Call("charSentHandler", 4);
            return (long)Get("_cwSendingTick") != before;
        }
        Assert.Equal(new[] { true, true, true, false, false }, Enumerable.Range(0, 5).Select(_ => Kept()));
        Call("NoteCwGiven", 1);   // more of ours
        Assert.True(Kept());
        Assert.False(Kept());
    }

    private static int Fresh => (int)typeof(FlexBase).GetField("TxKeyAdmissionFreshMs", Any)!.GetValue(null)!;

    private object Get(string field) => typeof(FlexBase).GetField(field, Any)!.GetValue(_s.Rig)!;

    private object? Call(string method, params object[] args) => typeof(FlexBase).GetMethod(method, Any)!.Invoke(_s.Rig, args);

    private void Set(string field, object value) => typeof(FlexBase).GetField(field, Any)!.SetValue(_s.Rig, value);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Control_a_slice_letter_interrupts_in_either_state(bool transmitting)
    {
        if (transmitting)
            typeof(Radio).GetField("_interlockState", Any)!.SetValue(_s.R.Radio, InterlockState.Transmitting);
        Press("Slice", Key.B);
        Assert.True(Assert.Single(Said()).Interrupts);
    }

    /// <summary>The over just ended with a warning still being said: a key cuts it, and it is said again.</summary>
    [Fact]
    public void An_urgent_transmit_warning_a_key_cut_is_said_again()
    {
        const string warning = "Transmit stopped.";
        ScreenReaderOutput.Speak(warning, SpeechIntent.Urgent, VerbosityLevel.Critical, subject: SpeechSubject.ReflectedPowerCut);
        Press("Slice", Key.Down);
        Thread.Sleep(2500);
        var said = Said();
        Assert.Equal(3, said.Length);
        Assert.Equal(warning, said[0].Text);
        Assert.StartsWith("Slice B", said[1].Text, StringComparison.Ordinal);
        Assert.Equal(warning, said[2].Text);
    }
}
