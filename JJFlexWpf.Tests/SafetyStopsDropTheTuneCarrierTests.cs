using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1492, ruled by Noel (J5, "drop both"): every safety stop of the push to
/// talk controller drops the tune carrier as well as the key. The lock's time
/// limit, the fifteen-minute limit, the held key's limit and the
/// reflected-power cut each asked only the key's off, so a tune carrier of
/// ours stayed on the air after "you are no longer transmitting".
/// </summary>
/// <remarks>
/// <b>At the bytes.</b> The radio is a vendored <see cref="Radio"/> on a fake
/// transport that writes nowhere (<see cref="ReportingRadio"/>), its queue run
/// by hand through the production dispatch, and every assertion counts the
/// commands that would have gone out. No window: an MTA thread, render off.
/// </remarks>
public sealed class SafetyStopsDropTheTuneCarrierTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string KeyOff = "xmit 0";
    private const string TuneOff = "transmit tune 0";

    private readonly ReportingRadio _r = new();
    private readonly PttSafetyController _controller;

    public SafetyStopsDropTheTuneCarrierTests()
    {
        AssertTheDeskIsSafe();
        Lexicon.Load(Lexicon.Partitions);
        _r.Rig.SuppressSpeech = true;
        _r.QueueByHand();
        _controller = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
    }

    public void Dispose()
    {
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        _r.Dispose();
    }

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private static object? Private(object on, string name, params object?[] args)
    {
        MethodInfo? m = typeof(PttSafetyController).GetMethod(name, Any);
        Assert.True(m != null, "production entry PttSafetyController." + name + " is missing");
        return m!.Invoke(on, args);
    }

    /// <summary>The offs written so far, in order.</summary>
    private string[] Offs()
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).Trim())
                .Where(w => w is KeyOff or TuneOff).ToArray();
    }

    private int Written(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Count(w => w.Substring(w.IndexOf('|') + 1).Trim() == command);
    }

    private void KeyUp(bool held)
    {
        _r.Interlock(InterlockState.Ready);
        if (held) _controller.PttDown(); else _controller.ToggleLock();
        _r.RunQueued();
        Assert.Equal(1, Written("xmit 1"));            // control: our key went out
    }

    private void TuneUp()
    {
        _r.Rig.TxTune = true;
        _r.RunQueued();
        Assert.Equal(1, Written("transmit tune 1"));   // control: our tune went out
        Assert.True(_r.Radio.TXTune);
    }

    /// <summary>100 W forward and 40 W back on one coherent pair, after the warning: the share rung cuts.</summary>
    private void CutWorthyReading()
    {
        object gate = typeof(FlexBase).GetField("_powerPairLock", Any)!.GetValue(_r.Rig)!;
        lock (gate)
        {
            long now = Stopwatch.GetTimestamp();
            foreach (var (field, value) in new (string, object)[]
                     { ("_PowerDBM", 50f), ("_ReflectedPower", 46.02f), ("_forwardStamp", now), ("_reflectedStamp", now) })
                typeof(FlexBase).GetField(field, Any)!.SetValue(_r.Rig, value);
        }
        typeof(PttSafetyController).GetField("_healthReflectedWarned", Any)!.SetValue(_controller, true);
    }

    private void Stop(string stop)
    {
        switch (stop)
        {
            case "the lock's time limit": Private(_controller, "EnterHardKillFromTimeout"); break;
            case "the fifteen-minute limit": Private(_controller, "HardKillNow", new object?[] { null }); break;
            case "the held key's limit": Private(_controller, "EndHoldAtLimit"); break;
            default:
                CutWorthyReading();
                Private(_controller, "CheckReflectedPower", _r.Rig);
                break;
        }
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);   // control: the stop ran
        _r.RunQueued();
    }

    public static IEnumerable<object[]> Stops() => new[]
    {
        new object[] { "the lock's time limit" },
        new object[] { "the fifteen-minute limit" },
        new object[] { "the held key's limit" },
        new object[] { "the reflected-power cut" },
    };

    [Theory]
    [MemberData(nameof(Stops))]
    public void A_safety_stop_writes_the_keys_off_and_then_the_tunes_off_once_each(string stop)
    {
        KeyUp(held: stop == "the held key's limit");
        if (stop == "the reflected-power cut")
        {
            // Judged with no tune up (a tune of ours stands the judgement down),
            // and a tune asked as the cut ends the transmission: dropped too.
            CutWorthyReading();
            _r.Rig.TxTune = true;
            Private(_controller, "CheckReflectedPower", _r.Rig);
            Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
            _r.RunQueued();
            Assert.Equal(0, Written("transmit tune 1"));   // the queued tune never starts
            Assert.False(_r.Radio.TXTune);
            Assert.Equal(1, Offs().Count(o => o == KeyOff));
            return;
        }
        TuneUp();
        Stop(stop);
        Assert.Equal(new[] { KeyOff, TuneOff }, Offs());
        Assert.False(_r.Radio.TXTune);
    }

    /// <summary>
    /// The cut's own unkey with a tune already up at the radio: the
    /// judgement stands down while a tune is up, so the unkey it asks is run
    /// directly, as the cut runs it.
    /// </summary>
    [Fact]
    public void The_unkey_every_safety_stop_asks_first_drops_a_tune_that_is_up()
    {
        KeyUp(held: false);
        TuneUp();
        Private(_controller, "AskTheSafetyStopsUnkeyFirst");
        _r.RunQueued();
        Assert.Equal(new[] { KeyOff, TuneOff }, Offs());
    }

    [Theory]
    [MemberData(nameof(Stops))]
    public void With_no_tune_up_no_tune_off_is_written_and_nothing_about_tune_is_said(string stop)
    {
        KeyUp(held: stop == "the held key's limit");
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Stop(stop);
        Assert.Equal(new[] { KeyOff }, Offs());
        string[] said = ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).ToArray();
        Assert.NotEmpty(said);                                               // control: the stop's own words
        Assert.DoesNotContain(said, m => m.Contains("tune", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Another station's carrier up: a stop for safety still asks nothing, for either carrier.</summary>
    [Fact]
    public void A_safety_stop_writes_both_offs_whatever_station_the_radio_reports_transmitting()
    {
        KeyUp(held: false);
        TuneUp();
        typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, 0x7777u);
        _r.Interlock(InterlockState.Transmitting);
        Assert.True(_r.Rig.ReadTuneStanding().AnotherStationTransmitting);   // control
        Stop("the lock's time limit");
        Assert.Equal(new[] { KeyOff, TuneOff }, Offs());
    }

    /// <summary>An ordinary release is still the key's alone: a tune the operator started stays.</summary>
    [Fact]
    public void An_ordinary_release_leaves_the_tune_carrier_alone()
    {
        KeyUp(held: true);
        TuneUp();
        _controller.PttUp();
        _r.RunQueued();
        Assert.Equal(new[] { KeyOff }, Offs());
        Assert.True(_r.Radio.TXTune);
    }
}
