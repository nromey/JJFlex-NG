using System;
using System.Reflection;
using System.Runtime.InteropServices;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Time asleep counts toward every transmit limit (#1271, repair round 1).
/// On .NET 11 <c>Environment.TickCount64</c> leaves out the time the computer
/// spends asleep or hibernating, and a WPF <c>DispatcherTimer</c> times its
/// own interval the same way. A lock that slept 300 seconds against a
/// 180-second limit woke with about 20 seconds counted, and the fifteen-minute
/// hard kill was late by the whole sleep, still keyed if the radio's
/// connection survived. Codex's check found it at <c>0331e931f</c>. The limits
/// now read <see cref="SleepInclusiveClock"/>, and the controller checks every
/// limit the moment Windows reports the resume.
/// </summary>
/// <remarks>
/// <para><b>A sleep, simulated.</b> The controller's injectable clocks
/// (<c>TransmitClockMs</c>, <c>HoldClockMs</c>) are moved forward with no timer
/// ticking, which is what a sleep looks like to the app. The resume is the
/// controller's own <c>OnSystemResumed</c>, invoked as the power event would
/// post it. Nothing sleeps, nothing is keyed: the rig is an unconnected
/// <see cref="FlexBase"/> whose transmit writes go nowhere, and this test
/// process never subscribes to system power events.</para>
/// <para><b>Desk safety.</b> No window: every test asserts an MTA thread first,
/// where WPF refuses to build any element. <see cref="QuietRun"/> has render
/// off; chirps and push-to-talk speech are off.</para>
/// </remarks>
public sealed class SleepAcrossTransmitLimitTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const long Timeout = 180;
    private static readonly long KillMs = PttConfig.HardKillSeconds * 1000L;

    private readonly FlexBase _rig;
    private readonly PttSafetyController _controller;
    private long _now = 5_000_000;

    public SleepAcrossTransmitLimitTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _controller = new PttSafetyController(() => _rig, () => true, new PttConfig
        {
            TimeoutSeconds = (int)Timeout,
            ChirpEnabled = false,
            SpeechEnabled = false,
        });
        SetClock("TransmitClockMs");
        SetClock("HoldClockMs");
    }

    public void Dispose()
    {
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        _rig.Dispose();
    }

    // ---- plumbing, by name: a missing production member is a red test ----

    private static void Guard()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
    }

    private void SetClock(string name)
    {
        var p = typeof(PttSafetyController).GetProperty(name, Any);
        Assert.True(p != null, "production clock PttSafetyController." + name + " is missing");
        p!.SetValue(_controller, (Func<long>)(() => _now));
    }

    private Func<long> DefaultClock(string name)
    {
        var fresh = new PttSafetyController(() => _rig, () => true, new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        try
        {
            var p = typeof(PttSafetyController).GetProperty(name, Any);
            Assert.True(p != null, "production clock PttSafetyController." + name + " is missing");
            return (Func<long>)p!.GetValue(fresh)!;
        }
        finally { fresh.Dispose(); }
    }

    private void Invoke(string method)
    {
        var m = typeof(PttSafetyController).GetMethod(method, Any);
        Assert.True(m != null, "production entry PttSafetyController." + method + " is missing");
        m!.Invoke(_controller, m.GetParameters().Length == 0 ? null : new object?[] { null, EventArgs.Empty });
    }

    /// <summary>The computer sleeps for <paramref name="ms"/>: the clocks move, no timer ticks.</summary>
    private void Sleep(long ms) => _now += ms;

    private void Resume() => Invoke("OnSystemResumed");

    private void Lock()
    {
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);   // positive control: locked
    }

    private void Hold()
    {
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // positive control: held
    }

    // ---- the lock's timeout ----

    [Fact]
    public void A_lock_that_sleeps_past_its_timeout_is_ended_the_moment_the_computer_wakes()
    {
        Guard();
        Lock();
        Sleep(20_000);
        Invoke("WarningTimerTick");
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);   // 20 s awake: nothing

        Sleep(300_000);   // Codex's probe: 300 s asleep against a 180 s limit
        Resume();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_lock_that_slept_past_its_timeout_is_ended_by_the_first_tick_after_waking_too()
    {
        // The resume event is the fast path; the tick that follows a sleep must
        // also see the sleep, so a lost or late power event cannot leave it keyed.
        Guard();
        Lock();
        Sleep((Timeout + 1) * 1000);
        Invoke("WarningTimerTick");
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void Waking_before_the_timeout_ends_nothing_and_the_ladder_carries_on()
    {
        Guard();
        Lock();
        Sleep(100_000);
        Resume();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        Sleep((Timeout - 100 - 5) * 1000);   // 175 s counted: the last warning
        Invoke("WarningTimerTick");
        Assert.Equal(PttSafetyController.PttState.OhCrap, _controller.State);
    }

    // ---- the fifteen-minute hard kill ----

    [Fact]
    public void The_fifteen_minute_kill_ends_a_lock_that_sleeps_past_it_the_moment_the_computer_wakes()
    {
        Guard();
        Lock();
        // A recording riding the lock stands its timeout still (#835), so only
        // the hard kill can end this transmission: the test isolates it.
        _controller.BeginRecordingSendRide("a test recording", () => true);
        Sleep(KillMs + 1_000);
        Resume();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void The_fifteen_minute_kill_is_seen_by_the_first_ladder_tick_after_a_sleep()
    {
        Guard();
        Lock();
        _controller.BeginRecordingSendRide("a test recording", () => true);
        Sleep(KillMs - 1_000);
        Invoke("WarningTimerTick");
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);   // a second short: nothing
        Sleep(2_000);
        Invoke("WarningTimerTick");
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    // ---- the held key's limit ----

    [Fact]
    public void A_held_key_that_sleeps_past_its_fifteen_minutes_is_ended_the_moment_the_computer_wakes()
    {
        Guard();
        Hold();
        Sleep(KillMs + 1_000);
        Resume();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_held_key_waking_before_its_limit_is_still_held()
    {
        Guard();
        Hold();
        Sleep(60_000);
        Resume();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    [Fact]
    public void A_resume_with_nothing_keyed_does_nothing()
    {
        Guard();
        Sleep(KillMs * 2);
        Resume();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.False(_controller.IsTransmitting);
    }

    // ---- the clocks themselves ----

    [Theory]
    [InlineData("TransmitClockMs")]
    [InlineData("HoldClockMs")]
    [InlineData("ReleaseClockMs")]
    public void Every_transmit_limit_clock_counts_sleep_by_default(string clock)
    {
        Guard();
        MethodInfo expected = typeof(SleepInclusiveClock).GetMethod(nameof(SleepInclusiveClock.NowMs))!;
        Assert.Equal(expected, DefaultClock(clock).Method);
    }

    // Exported by kernelbase, not kernel32, although its page names kernel32.
    [DllImport("kernelbase.dll")]
    private static extern void QueryInterruptTime(out ulong interruptTime100ns);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong unbiased100ns);

    [Fact]
    public void The_sleep_inclusive_clock_reads_the_count_that_includes_sleep()
    {
        // QueryInterruptTime is the biased interrupt time, which includes
        // sleep; QueryUnbiasedInterruptTime, which .NET 11's TickCount64 reads,
        // leaves it out. On a machine that has slept since it started, the two
        // differ by the time asleep, and this tells them apart. On one that has
        // not, they agree, and this proves only that the clock is in step.
        Guard();
        QueryInterruptTime(out ulong biased);
        long now = SleepInclusiveClock.NowMs();
        Assert.True(QueryUnbiasedInterruptTime(out ulong unbiased));
        long biasedMs = (long)(biased / 10_000);
        long unbiasedMs = (long)(unbiased / 10_000);
        Assert.InRange(now - biasedMs, -100, 100);
        Assert.True(biasedMs - unbiasedMs >= -100, "the biased count is never behind the unbiased one");
        long a = SleepInclusiveClock.NowMs();
        long b = SleepInclusiveClock.NowMs();
        Assert.True(b >= a, "the clock never goes back");
    }
}
