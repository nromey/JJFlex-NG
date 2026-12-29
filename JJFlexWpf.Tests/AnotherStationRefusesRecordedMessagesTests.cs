using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1590 (ruled by Noel 2026-12-28, J34): a recorded message refuses while
/// another station on the same radio is transmitting, with the sentence push to
/// talk uses, before anything is changed on the radio.
/// </summary>
/// <remarks>
/// The other station is what a radio reports: its interlock transmitting under a
/// client handle that is not ours, read through FlexLib. No window: an MTA
/// thread, asserted, and a transport that writes nowhere.
/// </remarks>
[Collection("TuneDoors")]
public sealed class AnotherStationRefusesRecordedMessagesTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint TheirHandle = 0x7777;
    private static readonly Type Sender = typeof(VoiceMessageSender);
    private static string TheSentence => Lexicon.Get("audio.ptt.another_station_transmitting");

    private readonly ReportingRadio _r = new();
    private readonly PttSafetyController _controller;
    private readonly Func<PttSafetyController?>? _sourceWas = AudioWorkshopDialog.PttControllerSource;
    private long _now = 1_000_000;

    public AnotherStationRefusesRecordedMessagesTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        TuneDoors.UpOverride = _ => false;
        ZeroPowerDoors.AtZeroOverride = (_, _) => false;
        ZeroPowerDoors.NoCallsignOverride = _ => false;
        _controller = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false }) { RefusalClock = () => _now };
        AudioWorkshopDialog.PttControllerSource = () => _controller;
        TheirsUp();
        Written.Clear();
    }

    public void Dispose()
    {
        VoiceMessageSender.EndForConnection("the test is over");
        Static("_paused").SetValue(null, null);
        Static("_timer").SetValue(null, null);
        TuneDoors.UpOverride = null;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.Forget();
        AudioWorkshopDialog.PttControllerSource = _sourceWas;
        _controller.Dispose();
        SpeechStateReset.Now();
        _r.Dispose();
    }

    private List<string> Written => _r.Transport.Written;

    private void TheirsUp()
    {
        typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, TheirHandle);
        _r.Interlock(InterlockState.Transmitting);
        _r.MoxCache(true);      // the rig's own Transmit follows any station's interlock
        Assert.True(_r.Rig.ReadTuneStanding().AnotherStationTransmitting, "control: the radio names the other station");
    }

    private void TheirsDown()
    {
        typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, 0u);
        _r.Interlock(InterlockState.Ready);
        _r.MoxCache(false);
    }

    private static FieldInfo Static(string name) => Sender.GetField(name, Any)!;

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private void RefusedAndNothingStarted(List<string> said)
    {
        Assert.Equal(new[] { TheSentence }, said);
        Assert.False(VoiceMessageSender.InFlight);
        Assert.Empty(Written);
    }

    private static object Info(FlexBase rig, Action handOff, SendSession session)
    {
        var infoType = Sender.GetNestedType("SendInfo", Any)!;
        object info = Activator.CreateInstance(infoType, true)!;
        infoType.GetField("Kind", Any)!.SetValue(info, Enum.Parse(Sender.GetNestedType("SendKind", Any)!, "ComputerRecording"));
        infoType.GetField("What", Any)!.SetValue(info, "the computer recording test");
        infoType.GetField("Session", Any)!.SetValue(info, session);
        infoType.GetField("Rig", Any)!.SetValue(info, rig);
        infoType.GetField("HandOff", Any)!.SetValue(info, handOff);
        return info;
    }

    // ── The doors ───────────────────────────────────────────────────────

    /// <summary>Every road's own door, by name: a message key, Play from computer (joining, and under the box), a slice under the box.</summary>
    [Theory]
    [InlineData("message")]
    [InlineData("computer joining")]
    [InlineData("computer box")]
    [InlineData("slice box")]
    public void Every_door_refuses_with_push_to_talks_sentence_and_changes_nothing(string door)
    {
        Action press = door switch
        {
            "message" => () => VoiceMessageSender.Send(_r.Rig, new CWMessageItem { Label = "CQ", Audio = "none" }),
            "computer joining" => () => VoiceMessageSender.SendComputerRecording(_r.Rig, "x.flac", SendRoute.JoinTransmission),
            "computer box" => () => VoiceMessageSender.SendComputerRecording(_r.Rig, "x.flac", SendRoute.Box),
            _ => () => VoiceMessageSender.SendSliceRecording(_r.Rig, SliceRecorderTarget.ActiveSlice),
        };
        RefusedAndNothingStarted(Said(press));

        // Push to talk, on the same radio, says the very same thing.
        Assert.Equal(new[] { TheSentence }, Said(_controller.PttDown));
        _controller.PttUp();

        // Control: they let go, and the same press is no longer refused for them.
        TheirsDown();
        _now += 5_000;
        Assert.DoesNotContain(TheSentence, Said(press));
    }

    [Fact]
    public void A_held_key_is_refused_each_time_and_said_once()
    {
        void Press() => VoiceMessageSender.Send(_r.Rig, new CWMessageItem { Label = "CQ", Audio = "none" });
        int said = 0;
        _controller.AnotherStationRefusalSaid = _ => said++;
        for (int i = 0; i < 4; i++) { Press(); _now += 250; }
        Assert.Equal(1, said);
        Assert.False(VoiceMessageSender.InFlight);
        _now += 5_000;
        Press();
        Assert.Equal(2, said);
    }

    [Fact]
    public void With_no_push_to_talk_controller_it_is_asked_all_the_same()
    {
        AudioWorkshopDialog.PttControllerSource = null;
        RefusedAndNothingStarted(Said(() =>
            VoiceMessageSender.Send(_r.Rig, new CWMessageItem { Label = "CQ", Audio = "none" })));
    }

    // ── The other station came up after the door ────────────────────────

    [Fact]
    public void The_last_step_refuses_too_and_what_it_would_take_over_from_goes_on()
    {
        bool handedOff = false;
        object info = Info(_r.Rig, () => handedOff = true, new SendSession(60));
        _r.QueueByHand();
        RefusedAndNothingStarted(Said(() => Sender.GetMethod("BeginAndLaunch", Any)!.Invoke(null, new object[]
            { _r.Rig, info, "test", new TxAudioFile.Loaded { Mono = new float[4800], SampleRate = 48000, Name = "the test" } })));
        _r.RunQueued();
        Assert.Empty(Written);       // no key, no monitor, no file
        Assert.False(handedOff);
    }

    private sealed class NeverStarted : IVoiceMessageRig
    {
        public bool Transmit { get => false; set => Assert.Fail("the send keyed the radio"); }
        public bool FilePlaying => false;
        public bool FileReachedEnd => false;
        public double FileSeconds => 60.0;
        public bool VoxOn => false;
        public void FileStart() => Assert.Fail("the recording started");
        public void FileStartForVox() => FileStart();
        public void StopOwnStart() { }
        public void LetGoOfOwnKey() { }
        public void FileStop() { }
    }

    [Fact]
    public void A_box_send_that_met_another_station_while_it_waited_refuses_instead_of_joining()
    {
        // An unconnected radio has no VOX to pause, so the box road runs through
        // to its key; the other station is the controller's own reading.
        using var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _controller.AnotherStationTransmitting = _ => true;
        var session = new SendSession(60);
        session.PauseBeforeKeying();                      // carrying on, so the place is there to lose
        object info = Info(rig, () => Assert.Fail("handed off"), session);
        var said = Said(() => ((Task)Sender.GetMethod("BeginBoxAsync", Any)!.Invoke(null, new object?[]
            { rig, info, new NeverStarted(), false, (Action)(() => Assert.Fail("the send joined their transmission")) })!)
            .GetAwaiter().GetResult());
        Assert.Equal(new[] { TheSentence }, said);
        Assert.Same(info, Static("_paused").GetValue(null));   // back at its paused place
        Assert.Null(Static("_send").GetValue(null));
    }

    [Fact]
    public void A_paused_send_stays_paused_and_says_the_same()
    {
        var session = new SendSession(60);
        session.PauseBeforeKeying();
        object info = Info(_r.Rig, () => { }, session);
        typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(_r.Rig, true);   // a send paused on a radio that has gone ends instead
        Static("_paused").SetValue(null, info);
        Assert.Equal(new[] { TheSentence }, Said(() => Assert.True(VoiceMessageSender.AnswerPlayFromComputer())));
        Assert.True(VoiceMessageSender.Paused);
        Assert.Same(info, Static("_paused").GetValue(null));
        Assert.Empty(Written);
    }
}
