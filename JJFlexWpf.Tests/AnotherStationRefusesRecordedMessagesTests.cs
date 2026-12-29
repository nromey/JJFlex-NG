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

    // ── Whose transmission it is, when the radio does not say (repair 1) ──

    private const uint OurHandle = 0x1234;

    private void OnTheAir(InterlockState state, uint namedClient)
    {
        typeof(FlexBase).GetField("clientHandle", Any)!.SetValue(_r.Rig, OurHandle);
        typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, namedClient);
        _r.Interlock(state);
        _r.MoxCache(state is InterlockState.Transmitting);
    }

    private bool Refused(bool controller, out List<string> said)
    {
        bool refused = false;
        _now += 5_000;
        said = Said(() => refused = (bool)Sender.GetMethod("RefuseOverAnotherStation", Any)!.Invoke(null,
            new object?[] { _r.Rig, controller ? _controller : null })!);
        return refused;
    }

    /// <summary>The radio transmits, or is about to, and names nobody; nothing here keyed it.</summary>
    [Theory]
    [InlineData(InterlockState.Transmitting, true)]
    [InlineData(InterlockState.Transmitting, false)]
    [InlineData(InterlockState.PTTRequested, true)]
    [InlineData(InterlockState.UnkeyRequested, false)]
    public void A_transmission_with_no_name_is_refused_and_push_to_talk_is_not(InterlockState state, bool controller)
    {
        OnTheAir(state, 0);
        Assert.True(Refused(controller, out var said));
        Assert.Equal(new[] { TheSentence }, said);
        Assert.Empty(Written);
        // #911: what push to talk and the lock ask is what it was. Doubt refuses neither.
        Assert.False(_controller.RefuseWhileAnotherStationTransmits("push to talk"));
        Assert.False(_controller.RefuseWhileAnotherStationTransmits("the lock key"));
    }

    [Fact]
    public void A_message_key_pressed_into_a_transmission_with_no_name_starts_nothing()
    {
        OnTheAir(InterlockState.Transmitting, 0);
        RefusedAndNothingStarted(Said(() => VoiceMessageSender.Send(_r.Rig, new CWMessageItem { Label = "CQ", Audio = "none" })));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Our_own_named_transmission_and_a_silent_radio_let_a_message_through(bool controller)
    {
        OnTheAir(InterlockState.Transmitting, OurHandle);
        Assert.Equal(OurHandle, _r.Rig.ReadTuneStanding().OwnClient);
        Assert.False(Refused(controller, out var said));
        Assert.Empty(said);
        OnTheAir(InterlockState.Ready, 0);
        Assert.False(Refused(controller, out _));
        OnTheAir(InterlockState.Receive, TheirHandle);   // a name left over from an over that has ended
        Assert.False(Refused(controller, out _));
    }

    /// <summary>
    /// Our key was just pressed and the radio has not named us yet: ours, from
    /// the press until the radio says receive after our release. A name, once
    /// there is one, decides.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Our_own_key_the_radio_has_not_named_yet_is_ours(bool controller)
    {
        OnTheAir(InterlockState.Ready, 0);
        _r.QueueByHand();
        _r.Rig.Transmit = true;
        _r.RunQueued();
        Assert.Contains(Written, w => w.Contains("xmit 1", StringComparison.Ordinal));
        OnTheAir(InterlockState.PTTRequested, 0);
        Assert.False(Refused(controller, out _));
        OnTheAir(InterlockState.Transmitting, 0);
        Assert.False(Refused(controller, out _));

        OnTheAir(InterlockState.Transmitting, TheirHandle);
        Assert.True(Refused(controller, out _));        // it was theirs after all

        OnTheAir(InterlockState.Transmitting, OurHandle);
        _r.Rig.Transmit = false;
        _r.RunQueued();
        Assert.Contains(Written, w => w.Contains("xmit 0", StringComparison.Ordinal));
        OnTheAir(InterlockState.UnkeyRequested, 0);
        Assert.False(Refused(controller, out _));
        OnTheAir(InterlockState.Receive, 0);
        OnTheAir(InterlockState.Transmitting, 0);       // the next one is not ours
        Assert.True(Refused(controller, out _));
    }

    /// <summary>
    /// The radio ended our transmission itself, so our OFF was never written:
    /// the next one is not ours for that. A receive report between our ON and
    /// the radio's own transmit is the ordinary start, and ends nothing.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Our_key_is_over_once_the_radio_has_transmitted_and_reported_receive(bool controller, bool tune)
    {
        OnTheAir(InterlockState.Ready, 0);
        _r.QueueByHand();
        if (tune) _r.Rig.FlexTunerOn = true; else _r.Rig.Transmit = true;
        _r.RunQueued();
        Assert.Contains(Written, w => w.Contains(tune ? "transmit tune 1" : "xmit 1", StringComparison.Ordinal));
        OnTheAir(InterlockState.Receive, 0);             // still on its way
        OnTheAir(InterlockState.PTTRequested, 0);
        Assert.False(Refused(controller, out _));
        OnTheAir(InterlockState.Transmitting, OurHandle);
        Assert.False(Refused(controller, out _));

        OnTheAir(InterlockState.Receive, 0);             // the radio let go; no OFF of ours
        Assert.DoesNotContain(Written, w => w.Contains(tune ? "transmit tune 0" : "xmit 0", StringComparison.Ordinal));
        Assert.False(Refused(controller, out _));
        OnTheAir(InterlockState.Transmitting, 0);
        Assert.True(Refused(controller, out var said));
        Assert.Equal(new[] { TheSentence }, said);
        // The restores still take our key for possibly on, as before.
        Assert.False(_controller.RefuseWhileAnotherStationTransmits("push to talk"));
        if (!tune) Assert.NotNull(typeof(FlexBase.OwnKey).GetMethod("WhyNotEndedOn", Any)!.Invoke(_r.Rig.LatestOwnKey, new object?[] { _r.Radio.CurrentCommandConnection }));
    }

    /// <summary>
    /// FlexLib calls a radio Ready before it has said anything, and a new
    /// connection keeps what the last one said. Neither is the radio's word;
    /// its first report on this connection is.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_radio_that_has_reported_nothing_on_this_connection_is_refused(bool controller, bool reconnected)
    {
        using var fresh = new ReportingRadio();
        if (reconnected)
        {
            fresh.Interlock(InterlockState.Receive);
            Assert.Equal(TransmissionOwner.Nobody, fresh.Rig.WhoseTransmission());
            fresh.Transport.Reconnect();
        }
        Assert.NotEqual(InterlockState.None, fresh.Radio.InterlockState);
        var ptt = new PttSafetyController(() => fresh.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        bool Refuses(out List<string> said)
        {
            bool refused = false;
            said = Said(() => refused = (bool)Sender.GetMethod("RefuseOverAnotherStation", Any)!.Invoke(null,
                new object?[] { fresh.Rig, controller ? ptt : null })!);
            return refused;
        }
        Assert.True(Refuses(out var said));
        Assert.Equal(new[] { Lexicon.Get("audio.recorder.failed") }, said);

        // As a radio reports itself at every connect, unasked (the 8600's line log, 2026-11-08).
        fresh.Interlock(InterlockState.Receive, "tx_client_handle=0x00000000 reason= source= tx_allowed=0");
        Assert.False(Refuses(out said));
        Assert.Empty(said);
        ptt.Dispose();
    }

    /// <summary>Refused, and not said to be another station's: nobody read that.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_radio_a_message_is_refused_and_says_that(bool controller)
    {
        List<string> said;
        var radio = typeof(FlexBase).GetField("theRadio", Any)!;
        radio.SetValue(_r.Rig, null);
        try
        {
            Assert.True(Refused(controller, out said));
            Assert.Equal(new[] { Lexicon.Get("audio.no_radio_connected") }, said);
        }
        finally { radio.SetValue(_r.Rig, _r.Radio); }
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
