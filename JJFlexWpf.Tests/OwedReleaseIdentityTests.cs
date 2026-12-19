using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1442, repair round 8: an owed release of ours is correct. Codex's re-check
/// of round 7 found four gaps. A Ready reported between the refusal and the
/// debt's subscription was missed, so a quiet radio might never send it. A
/// debt ended whatever was on the air when it came due, including a carrier
/// keyed by the radio's own hardware input or a fresh tune of ours. CW clears
/// were owed once per stop with no end. And the Tune carrier button stayed
/// checked after a revoked ON that never went out, because the guard that
/// withheld its clean-up left FlexLib's cache reading on.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run
/// is silenced and that settings are isolated. The radio is a vendored
/// <see cref="Radio"/> on a fake transport that writes nowhere
/// (<see cref="ReportingRadio"/>), its queue run by hand. The button tests
/// build an unhosted toggle button and an uninitialized
/// <see cref="MainWindow"/> on a private STA thread with no presentation
/// source.
/// </remarks>
public sealed class OwedReleaseIdentityTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint OtherStation = 0x7777;

    private readonly ReportingRadio _r = new();

    public OwedReleaseIdentityTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _r.Rig.SuppressSpeech = true;
        _r.QueueByHand();
    }

    public void Dispose() => _r.Dispose();

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    private void AnotherStationReportsTransmitting()
    {
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Transmitting);
    }

    /// <summary>The other station's carrier is gone, and the radio's own push to talk (a foot switch, a hand microphone) keys at once.</summary>
    private void TheRadiosOwnPushToTalkKeys(string source)
    {
        TxClient(0);
        // The harness sets FlexLib's parsed values as its own reports do, then
        // delivers the line for the report record.
        PTTSource parsed = source switch
        {
            "MIC" => PTTSource.Mic, "ACC" => PTTSource.ACC, "RCA" => PTTSource.RCA, "SW" => PTTSource.SW, _ => PTTSource.None,
        };
        typeof(Radio).GetProperty(nameof(Radio.PTTSource))!.GetSetMethod(nonPublic: true)!.Invoke(_r.Radio, new object[] { parsed });
        typeof(Radio).GetProperty(nameof(Radio.InterlockState))!.GetSetMethod(nonPublic: true)!
            .Invoke(_r.Radio, new object[] { InterlockState.Transmitting });
        _r.Transport.Deliver("S0|interlock state=TRANSMITTING source=" + source);
    }

    private int WrittenCount(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Count(w => w.Substring(w.IndexOf('|') + 1).Trim() == command);
    }

    private int RigInt(string name) => (int)typeof(FlexBase).GetField(name, Any)!.GetValue(_r.Rig)!;
    private int Owed => (int)typeof(FlexBase).GetProperty("OwedOwnReleases", Any)!.GetValue(_r.Rig)!;

    private void OurKeyUp()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.Transmit = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: our key went out
    }

    /// <summary>Our key, released while another station's carrier is up: refused, and owed.</summary>
    private void OurReleaseIsOwed()
    {
        OurKeyUp();
        AnotherStationReportsTransmitting();
        _r.Rig.Transmit = false;
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);                                                // control: the debt exists
    }

    // ── The missed Ready: sampled once the debt subscribes ──

    private int OweDirectly(Func<bool> stillOwed, Action again)
    {
        typeof(FlexBase).GetMethod("OweOwnRelease", Any)!.Invoke(_r.Rig, new object?[]
        {
            _r.Radio, (CommandConnection)_r.Radio.CurrentCommandConnection!, "test release", stillOwed, again,
            null, true, _r.Rig.TransmissionsAsked,
        });
        return Owed;
    }

    [Fact]
    public void A_ready_that_came_before_the_debt_subscribed_is_not_waited_for_again()
    {
        AssertTheDeskIsSafe();
        // The other station's carrier ended (its Ready already parsed, its
        // report already raised) before this debt began listening.
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Ready);
        int ran = 0;
        Assert.Equal(0, OweDirectly(() => true, () => ran++));
        Assert.Equal(1, RigInt("OwedOwnReleasesQueuedAgain"));
        _r.RunQueued();
        Assert.Equal(1, ran);
    }

    [Fact]
    public void Control_a_debt_owed_while_the_other_carrier_is_still_up_waits_for_its_report()
    {
        AssertTheDeskIsSafe();
        AnotherStationReportsTransmitting();
        int ran = 0;
        Assert.Equal(1, OweDirectly(() => true, () => ran++));
        _r.RunQueued();
        Assert.Equal(0, ran);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(1, ran);
    }

    // ── Debt identity: an owed release ends only the key it was owed for ──

    [Fact]
    public void An_owed_unkey_is_dropped_when_the_radios_own_push_to_talk_keys_before_it_is_due()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        TheRadiosOwnPushToTalkKeys("MIC");                                    // a foot switch, a hand microphone
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));                             // not over the operator's own key
        Assert.Equal(0, Owed);
        Assert.Equal(1, RigInt("OwedOwnReleasesDroppedForAnotherTransmission"));
    }

    [Fact]
    public void Control_an_owed_unkey_due_with_a_software_source_report_still_goes()
    {
        // The case this round cannot tell apart (our own request still held,
        // or VOX), left to the owed release as before and reported.
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        TheRadiosOwnPushToTalkKeys("SW");
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, RigInt("OwedOwnReleasesDroppedForAnotherTransmission"));
    }

    [Fact]
    public void An_owed_unkey_meeting_the_radios_own_push_to_talk_at_its_bytes_is_not_written()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        TxClient(0);
        _r.Interlock(InterlockState.Ready);                                   // due, and queued
        Assert.Equal(1, RigInt("OwedOwnReleasesQueuedAgain"));
        bool reached = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (reached || m.Substring(m.IndexOf('|') + 1).Trim() != "xmit 0") return;
            reached = true;
            TheRadiosOwnPushToTalkKeys("ACC");
        };
        try { _r.RunQueued(); }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.True(reached, "control: the retry reached its bytes");
        Assert.Equal(0, WrittenCount("xmit 0"));
    }

    [Fact]
    public void An_owed_unkey_is_dropped_when_a_fresh_tune_of_ours_is_asked_before_it_is_due()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.TxTune = true;                                                 // a fresh transmission of ours, of another kind
        TxClient(0);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));                             // the tune is not cut by the old key's debt
        Assert.Equal(1, WrittenCount("transmit tune 1"));
        Assert.Equal(1, RigInt("OwedOwnReleasesDroppedForAnotherTransmission"));
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void Two_releases_of_the_same_key_owe_it_once()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.Transmit = false;                                              // a second release of the same key
        _r.RunQueued();
        Assert.Equal(1, Owed);
    }

    // ── The CW queue's clear: once per connection, void after a new send ──

    private void CwSentThisConnection()
    {
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(_r.Rig, _r.Radio.GetCWX());
        typeof(FlexBase).GetField("_cwSentThisConnection", Any)!.SetValue(_r.Rig, true);
    }

    [Fact]
    public void A_cw_clear_is_owed_once_however_many_stops_are_refused()
    {
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();
        _r.Rig.StopCW();
        _r.Rig.StopCW();
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("cwx clear"));
        Assert.Equal(1, Owed);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("cwx clear"));                          // control: owed, and it goes once
    }

    [Fact]
    public void An_owed_cw_clear_is_dropped_once_new_cw_text_is_sent_after_it()
    {
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();
        _r.RunQueued();
        Assert.Equal(1, Owed);
        // New CW text handed on after the stop (sendCWChar and sendCWString
        // count it as they hand it to the keyer).
        var sends = typeof(FlexBase).GetField("_cwSends", Any)!;
        sends.SetValue(_r.Rig, (long)sends.GetValue(_r.Rig)! + 1);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("cwx clear"));                          // the new text is what the operator wants sent
    }

    [Fact]
    public void Both_cw_senders_count_only_text_that_went_out()
    {
        // Round 8 pinned the count BEFORE the hand-on, so text the transport
        // refused voided a clear it never followed. Round 9 (Codex's re-check
        // of round 8: only a request that reached the bytes voids an owed
        // release) counts it after the send, and only when it was written.
        AssertTheDeskIsSafe();
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "Radios", "FlexBase.MainThread.cs"));
        foreach (string sender in new[] { "private void sendCWChar(", "private void sendCWString(" })
        {
            int at = src.IndexOf(sender, StringComparison.Ordinal);
            Assert.True(at > 0, sender);
            int end = src.IndexOf("\n        }", at, StringComparison.Ordinal);
            string body = src.Substring(at, end - at);
            Assert.Contains("SendCwTextCounted(", body);
            Assert.DoesNotContain("cwx.Send(", body);
            Assert.DoesNotContain("_cwSends", body);
        }
        int helper = src.IndexOf("private void SendCwTextCounted(", StringComparison.Ordinal);
        Assert.True(helper > 0);
        string h = src.Substring(helper, src.IndexOf("\n        }", helper, StringComparison.Ordinal) - helper);
        int lastSend = h.LastIndexOf("cwx.Send(", StringComparison.Ordinal);
        int count = h.IndexOf("if (written) System.Threading.Interlocked.Increment(ref _cwSends);", StringComparison.Ordinal);
        Assert.True(count > lastSend && lastSend > 0, "counted after the send, and only when it was written");
    }

    // ── The Tune carrier button after a revoked ON whose clean-up off was withheld ──

    /// <summary>
    /// Our tune ON, revoked at its bytes by its NotKeyed answer, as another
    /// station's report lands: the ON is never written, and its clean-up off
    /// is withheld for that station's carrier. FlexLib's setter cached on.
    /// </summary>
    private void ARevokedTuneWhoseCleanUpIsWithheld()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        long thisTune = _r.Rig.TuneOnsAsked;
        bool reached = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (reached || m.Substring(m.IndexOf('|') + 1).Trim() != "transmit tune 1") return;
            reached = true;
            _r.Rig.RevokeTuneOnsThrough(thisTune, "test: its NotKeyed answer");
            AnotherStationReportsTransmitting();
        };
        try { _r.RunQueued(); }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.True(reached, "control: the ON reached its bytes");
        Assert.Equal(0, WrittenCount("transmit tune 1"));                    // never written
        Assert.Equal(0, WrittenCount("transmit tune 0"));                    // its clean-up withheld
        // Since Sprint 49's merge into main, FlexLib's own setter puts its tune
        // flag back when its line is refused before any byte (MIGRATION.md item
        // 35), unless a report of the flag arrived since, so this refused ON no
        // longer leaves the cache on by itself. A report that lands between
        // still does, and that stale on is what this guards against, so it is
        // planted in FlexLib's own field.
        _r.Radio.GetType().GetField("_txTune", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_r.Radio, true);
        Assert.True(_r.Radio.TXTune, "control: FlexLib's cache reads on for a line never written");
    }

    [Fact]
    public void A_revoked_tune_never_written_does_not_read_as_ours_when_its_clean_up_is_withheld()
    {
        AssertTheDeskIsSafe();
        ARevokedTuneWhoseCleanUpIsWithheld();
        Assert.Equal(false, _r.Rig.TuneAskedOrUpWithoutWaiting);
        bool? shown = null;
        OnAnUnhostedTuneButton((main, button) => { main.TuneToggleFollowsTheFlag(); shown = button.IsChecked; });
        Assert.Equal(false, shown);
    }

    [Fact]
    public void Control_a_later_tune_of_ours_reads_as_ours_again()
    {
        AssertTheDeskIsSafe();
        ARevokedTuneWhoseCleanUpIsWithheld();
        TxClient(0);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();                                                       // the owed clean-up goes
        _r.Rig.TxTune = true;                                                 // and a fresh tune of ours
        Assert.Equal(true, _r.Rig.TuneAskedOrUpWithoutWaiting);
        _r.RunQueued();
        Assert.Equal(true, _r.Rig.TuneAskedOrUpWithoutWaiting);
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    // ── The 50 ms re-ask has a limit, and stops when the rig goes ──

    [Fact]
    public void The_tune_buttons_re_ask_gives_up_at_its_limit()
    {
        AssertTheDeskIsSafe();
        int givenUp = -1;
        bool pendingAtTheLimit = true;
        OnAnUnhostedTuneButton((main, button) =>
        {
            var letGo = HoldTheTuneWriteLock();
            try
            {
                for (int i = 0; i < MainWindow.TuneToggleSettleLimit; i++)
                {
                    if (i == 0) main.TuneToggleFollowsTheFlag();
                    else main.TuneToggleSettleTick();                         // the settle timer's tick, each time
                    Assert.True(main.TuneToggleSettlePending, "control: asked again " + i);
                }
                main.TuneToggleSettleTick();
                pendingAtTheLimit = main.TuneToggleSettlePending;
                givenUp = main.TuneToggleSettlesGivenUp;
            }
            finally { letGo(); }
        });
        Assert.False(pendingAtTheLimit);
        Assert.Equal(1, givenUp);
    }

    [Fact]
    public void The_tune_buttons_re_ask_stops_when_the_rig_goes()
    {
        AssertTheDeskIsSafe();
        int givenUp = -1;
        bool? checkedAfter = null;
        OnAnUnhostedTuneButton((main, button) =>
        {
            var letGo = HoldTheTuneWriteLock();
            try
            {
                main.TuneToggleFollowsTheFlag();
                Assert.True(main.TuneToggleSettlePending, "control: asked again");
                main.RigControl = null;                                       // a disconnect
                main.TuneToggleSettleTick();                                  // the settle timer's tick
                Assert.False(main.TuneToggleSettlePending);
                givenUp = main.TuneToggleSettlesGivenUp;
                checkedAfter = button.IsChecked;
            }
            finally { letGo(); }
        });
        Assert.Equal(1, givenUp);
        Assert.Equal(true, checkedAfter);                                     // left as it is, not asked again
    }

    private void OnAnUnhostedTuneButton(Action<MainWindow, System.Windows.Controls.Primitives.ToggleButton> run)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var button = new System.Windows.Controls.Primitives.ToggleButton { IsChecked = true };
                Assert.Null(System.Windows.PresentationSource.FromVisual(button));
                var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("TuneToggleButton", Any)!.SetValue(main, button);
                main.RigControl = _r.Rig;
                run(main, button);
            }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the button test did not finish");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private Action HoldTheTuneWriteLock()
    {
        object gate = typeof(FlexBase).GetField("_tuneWriteGate", Any)!.GetValue(_r.Rig)!;
        var held = new System.Threading.ManualResetEventSlim();
        var release = new System.Threading.ManualResetEventSlim();
        var holder = new System.Threading.Thread(() =>
        {
            lock (gate) { held.Set(); release.Wait(30_000); }
        }) { IsBackground = true };
        holder.Start();
        Assert.True(held.Wait(10_000), "control: the lock was taken");
        return () => { release.Set(); Assert.True(holder.Join(10_000)); };
    }
}
