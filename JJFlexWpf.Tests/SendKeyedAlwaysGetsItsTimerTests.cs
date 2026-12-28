using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Threading;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1567: once a box send has keyed the radio, an error in the steps between the
/// key and the send's timer no longer leaves it keyed with nothing watching. The
/// timer is what sees the recording end and lets the key go.
/// </summary>
/// <remarks>
/// The production box road, <c>BeginBoxAsync</c>, with an unconnected
/// <see cref="FlexBase"/> whose writes go nowhere and a fake recording. The timer's
/// own tick is invoked; no dispatcher is pumped. No window: an MTA thread, asserted.
/// </remarks>
[Collection("TuneDoors")]
public sealed class SendKeyedAlwaysGetsItsTimerTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type Sender = typeof(VoiceMessageSender);

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly Func<PttSafetyController?>? _sourceWas = AudioWorkshopDialog.PttControllerSource;
    private readonly FakeRecording _recording = new();

    public SendKeyedAlwaysGetsItsTimerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
        TuneDoors.UpOverride = _ => false;
        ZeroPowerDoors.AtZeroOverride = (_, _) => false;
        ZeroPowerDoors.NoCallsignOverride = _ => false;
        AudioWorkshopDialog.PttControllerSource = null;
    }

    public void Dispose()
    {
        VoiceMessageSender.EndForConnection("the test is over");
        Assert.Null(Static("_send").GetValue(null));
        TuneDoors.UpOverride = null;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.Forget();
        AudioWorkshopDialog.PttControllerSource = _sourceWas;
        SpeechStateReset.Now();
        _rig.Dispose();
    }

    private sealed class FakeRecording : IVoiceMessageRig
    {
        public readonly List<string> Calls = new();
        public bool Transmit { get; set; }          // the radio's own report, the test's to set
        public bool FilePlaying { get; set; }
        public bool FileReachedEnd { get; set; }
        public double FileSeconds => 60.0;
        public bool VoxOn => false;
        public void FileStart() { Calls.Add("start"); FilePlaying = true; }
        public void FileStartForVox() => FileStart();
        public void FileStop() { Calls.Add("stop"); FilePlaying = false; }
    }

    private static FieldInfo Static(string name)
    {
        var f = Sender.GetField(name, Any);
        Assert.True(f != null, "production field VoiceMessageSender." + name + " is missing");
        return f!;
    }

    private async Task KeyABoxSend(Action handOff)
    {
        var infoType = Sender.GetNestedType("SendInfo", Any)!;
        object info = Activator.CreateInstance(infoType, true)!;
        infoType.GetField("Kind", Any)!.SetValue(info, Enum.Parse(Sender.GetNestedType("SendKind", Any)!, "ComputerRecording"));
        infoType.GetField("What", Any)!.SetValue(info, "the computer recording test");
        infoType.GetField("Session", Any)!.SetValue(info, new SendSession(60));
        infoType.GetField("Rig", Any)!.SetValue(info, _rig);
        infoType.GetField("HandOff", Any)!.SetValue(info, handOff);
        var begin = Sender.GetMethod("BeginBoxAsync", Any);
        Assert.True(begin != null, "production road VoiceMessageSender.BeginBoxAsync is missing");
        await (Task)begin!.Invoke(null, new object?[]
            { _rig, info, _recording, false, (Action)(() => Assert.Fail("the send joined instead of keying")) })!;
    }

    private void TheSendRunsAndItsEndComes()
    {
        var send = (VoiceMessageSend?)Static("_send").GetValue(null);
        Assert.True(send != null, "the send keyed the radio and nothing is watching it");
        Assert.True(send!.WeKeyed);
        Assert.True(((DispatcherTimer?)Static("_timer").GetValue(null))?.IsEnabled == true, "the send has no timer");

        var tick = Sender.GetMethod("OnTick", Any)!;
        _recording.Transmit = true;                       // the radio reports the key
        tick.Invoke(null, new object?[] { null, EventArgs.Empty });
        Assert.False(send.Finished);
        _recording.FileReachedEnd = true;
        _recording.FilePlaying = false;
        for (int i = 0; i < 3 && !send.Finished; i++) tick.Invoke(null, new object?[] { null, EventArgs.Empty });
        Assert.Equal(VoiceMessageOutcome.Sent, send.Outcome);
        Assert.Null(Static("_send").GetValue(null));      // settled: the key let go, VOX given back
    }

    [Fact]
    public async Task Control_a_hand_off_that_works_runs_once_and_the_send_ends_at_its_end()
    {
        int handed = 0;
        await KeyABoxSend(() => handed++);
        Assert.Equal(1, handed);
        TheSendRunsAndItsEndComes();
    }

    [Fact]
    public async Task A_hand_off_that_throws_leaves_the_send_running_and_its_end_still_comes()
    {
        bool ran = false;
        await KeyABoxSend(() => { ran = true; throw new InvalidOperationException("the speakers would not stop"); });
        Assert.True(ran);
        TheSendRunsAndItsEndComes();
    }

    /// <summary>The other step between the key and the timer: noting what the send's notice said, and its tone.</summary>
    [Fact]
    public async Task A_notice_step_that_throws_after_the_key_leaves_the_send_running_too()
    {
        bool keyed = false, threw = false;
        AudioWorkshopDialog.PttControllerSource = () =>
        {
            if (keyed && !threw) { threw = true; throw new InvalidOperationException("no controller to ask"); }
            return null;
        };
        await KeyABoxSend(() => keyed = true);
        Assert.True(threw, "control: the step after the key threw");
        TheSendRunsAndItsEndComes();
    }
}
