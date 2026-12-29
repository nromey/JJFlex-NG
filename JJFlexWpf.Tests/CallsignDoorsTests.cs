using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Tests.Infrastructure;
using NAudio.Wave;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// No callsign, no transmit (#335) at the operator's doors: push to talk, the
/// lock, a check's own key, and every door that asks
/// <see cref="ZeroPowerDoors.RefuseTransmit"/> or
/// <see cref="ZeroPowerDoors.RefuseTune"/>. Ruled by Noel 2026-11-08: every
/// keying JJ Flexible starts is refused, the checks included, with one
/// sentence naming the missing callsign and where to enter it.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread and an unconnected <see cref="FlexBase"/>
/// whose writes go nowhere. The operator's callsign is stood in for by
/// <see cref="ZeroPowerDoors.NoCallsignOverride"/>; the radio-side chokepoints
/// are walked against the vendor fake radio in
/// <c>Radios.Tests.CallsignGateTests</c>. Shares ZeroPowerDoors' process-wide
/// overrides with <see cref="ZeroPowerDoorsTests"/>, so the same collection.
/// <para><b>The check is turned ON for this class (#1306).</b> Since 2026-11-24
/// it is the operator's choice and starts off (ruled by Noel), and the doors
/// ask the switch before the test override, so every refusal here first turns
/// the check on, explicitly. These tests pinned "no callsign always refuses",
/// which is now the ON behaviour. What OFF does is held at the end.</para>
/// </remarks>
[Collection("TuneDoors")]
public sealed class CallsignDoorsTests : IDisposable
{
    // #1306: the sentence names both ways forward, a callsign or turning the check off (Noel's words, edits sheet of 2026-12-07).
    private const string NoCall = "This command requires an operator callsign. Enter your callsign under Operators in the Radio menu, or clear Require a callsign to transmit under Tools, Settings, License to enable transmission without an entered callsign.";
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly PttSafetyController _controller;
    private readonly VerbosityLevel _verbosityWas;
    private bool _noCallsign = true;
    private long _now = 1_000_000;
    private readonly List<string> _answers = new();
    private readonly bool _checkWas = FlexBase.CallsignCheckOn;

    public CallsignDoorsTests()
    {
        FlexBase.CallsignCheckOn = true;   // #1306: the refusals below are the check turned on
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (rig, tune) => false;   // power is fine: only the callsign decides
        ZeroPowerDoors.NoCallsignOverride = rig => ReferenceEquals(rig, _rig) && _noCallsign;
        ZeroPowerDoors.Clock = () => _now;
        ZeroPowerDoors.Answered = _answers.Add;
        VoiceMessageSender.WhoseOverride = _ => TransmissionOwner.Nobody;   // no radio here to read (#1590)
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
    }

    public void Dispose()
    {
        FlexBase.CallsignCheckOn = _checkWas;
        VoiceMessageSender.WhoseOverride = null;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.SimpleVoxOverride = null;
        ZeroPowerDoors.BreakInOverride = null;
        ZeroPowerDoors.Answered = null;
        ZeroPowerDoors.Clock = () => Environment.TickCount64;
        ZeroPowerDoors.Forget();
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
        try { _rig.Dispose(); } catch { }
    }

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    [Fact]
    public void Push_to_talk_is_refused_aloud_and_keys_nothing()
    {
        Assert.Equal(new[] { NoCall }, Said(_controller.PttDown));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void Push_to_talk_keys_once_a_callsign_is_entered()
    {
        _noCallsign = false;             // the positive control: the same press on the same controller
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    [Fact]
    public void The_lock_is_refused_aloud_and_keys_nothing()
    {
        Assert.Equal(new[] { NoCall }, Said(_controller.ToggleLock));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    /// <summary>
    /// The difference from the zero-power rule: a check's own key is gated too.
    /// Before this, KeyForCheck went straight to Locked with no callsign.
    /// </summary>
    [Fact]
    public void A_checks_own_key_is_refused_too()
    {
        Assert.Equal(new[] { NoCall }, Said(_controller.KeyForCheck));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        _noCallsign = false;
        _controller.KeyForCheck();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
    }

    [Fact]
    public void An_unlock_a_release_and_Escape_are_never_refused()
    {
        _noCallsign = false;
        _controller.ToggleLock();
        _noCallsign = true;              // the operator cleared the callsign while keyed
        Assert.DoesNotContain(NoCall, Said(_controller.ToggleLock));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _noCallsign = false;
        _controller.PttDown();
        _noCallsign = true;
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _noCallsign = false;
        _controller.ToggleLock();
        _noCallsign = true;
        _controller.EscapeUnlock();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_keying_press_asks_about_the_callsign_first()
    {
        Assert.True(ZeroPowerDoors.RefuseTransmitPress(_rig, "a send"));
        Assert.True(ZeroPowerDoors.RefuseTunePress(_rig, "the tune carrier"));
        Assert.Equal(new[] { "callsign: a send", "callsign: the tune carrier" }, _answers);
        _noCallsign = false;
        Assert.False(ZeroPowerDoors.RefuseTransmitPress(_rig, "a send"));
        Assert.False(ZeroPowerDoors.RefuseTunePress(_rig, "the tune carrier"));
    }

    /// <summary>
    /// The power-only question stays power-only: the slice recorder asks it
    /// about a recording started under a hardware push to talk, which keys
    /// nothing, so a missing callsign is no reason to refuse that.
    /// </summary>
    [Fact]
    public void The_power_only_question_does_not_ask_about_the_callsign()
    {
        Assert.False(ZeroPowerDoors.RefuseTransmit(_rig, "a slice recording"));
        Assert.False(ZeroPowerDoors.RefuseTune(_rig, "a door"));
        Assert.Empty(_answers);
    }

    /// <summary>
    /// Told the usual way, as the zero-power refusal is: the sentence at Terse,
    /// so the operator's own verbosity setting governs it.
    /// </summary>
    [Fact]
    public void The_refusal_is_told_the_usual_way_at_Terse()
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        Assert.Equal(new[] { NoCall }, Said(_controller.PttDown));
    }

    /// <summary>
    /// Said at Critical (ruled by Noel 2026-11-09 20:29, night question J9), so
    /// the operator's Off does not silence it: no key works until a callsign is
    /// entered. The Terse test above stays green either way; this is the one
    /// that tells the levels apart. The zero-power refusal staying at Terse is
    /// <c>ZeroPowerDoorsTests.The_sentence_is_not_Critical_so_the_operators_Off_silences_it</c>.
    /// </summary>
    [Fact]
    public void The_refusal_is_said_even_at_the_operators_Off()
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;       // what Off is
        Assert.Equal(new[] { NoCall }, Said(_controller.PttDown));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        _now += FreshPressGate.SameChordWindowMs + 1;
        Assert.Equal(new[] { NoCall }, Said(() => ZeroPowerDoors.RefuseTransmitPress(_rig, "a send")));
    }

    /// <summary>
    /// A menu press says it after the menu closes, and at the same Critical
    /// level: the delayed path carries the level too.
    /// </summary>
    [Fact]
    public void A_menu_refusal_is_said_after_the_menu_closes_even_at_Off()
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Assert.True(ZeroPowerDoors.RefuseTunePress(_rig, "the tune menu", afterMenu: true));
        Assert.Empty(ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker));   // not yet: the menu is closing
        var deadline = DateTime.UtcNow.AddSeconds(5);
        List<string> said;
        do
        {
            System.Threading.Thread.Sleep(50);
            said = ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).ToList();
        } while (said.Count == 0 && DateTime.UtcNow < deadline);
        Assert.Equal(new[] { NoCall }, said);
    }

    // ── J8: turning VOX on with no callsign ──────────────────────────────

    private bool _simpleVox = true;
    private bool _breakIn;

    /// <summary>
    /// Turning simple VOX on is refused with the same sentence (ruled by Noel
    /// 2026-11-09 20:28, night question J8), and in CW, where the same control
    /// switches break-in, so is break-in (ruled 2026-11-11 11:51, J4): the
    /// doors ask both of the radio's answers, stood in for here. With no
    /// transmit slice the callsign is not the reason, and the door says the one
    /// that is (#1472).
    /// </summary>
    /// <remarks>Until J4 this test was <c>Turning_simple_VOX_on_is_refused_and_break_in_is_not</c>
    /// and pinned the opposite, as the open question then required.</remarks>
    [Fact]
    public void Turning_simple_VOX_or_break_in_on_is_refused()
    {
        ZeroPowerDoors.SimpleVoxOverride = rig => ReferenceEquals(rig, _rig) && _simpleVox;
        ZeroPowerDoors.BreakInOverride = rig => ReferenceEquals(rig, _rig) && _breakIn;
        Assert.Equal(new[] { NoCall }, Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX field"))));
        Assert.Equal(new[] { "callsign: the VOX field" }, _answers);

        _simpleVox = false; _breakIn = true;         // a CW transmit slice: break-in
        Assert.Equal(new[] { NoCall }, Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX menu"))));
        Assert.Equal(new[] { "callsign: the VOX field", "callsign: the VOX menu" }, _answers);

        _breakIn = false;                            // neither: this radio has no transmit slice (#1472)
        Assert.Equal(new[] { NoSlice }, Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX box"))));
        _answers.RemoveAt(2);

        _breakIn = true;
        _noCallsign = false;                         // the positive control: a callsign lets it through
        Assert.False(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX box"));
        _simpleVox = true; _breakIn = false;
        Assert.False(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX box"));
        Assert.Equal(2, _answers.Count);
    }

    private const string NoSlice = "No transmit slice is set";

    /// <summary>
    /// With no transmit slice the setter writes nothing, so the door says that
    /// instead of letting its caller announce "VOX on" (#1472): the real answer,
    /// read from an unconnected radio, with a callsign and without one.
    /// </summary>
    /// <remarks>Until #1472 this test was
    /// <c>With_no_transmit_slice_the_VOX_door_refuses_nothing</c> and pinned the fault.</remarks>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_transmit_slice_the_VOX_door_says_so_once(bool noCallsign)
    {
        _noCallsign = noCallsign;
        Assert.False(_rig.HasTransmitSlice);
        Assert.Equal(new[] { NoSlice }, Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX field"))));
        Assert.Single(_answers);
    }

    /// <summary>
    /// Asked of the transmit slice itself, never read out of "nothing would turn
    /// on" (#1472): a radio that has one, whose two questions both say no, and no
    /// radio at all are not told that no transmit slice is set.
    /// </summary>
    [Fact]
    public void The_missing_transmit_slice_is_said_only_when_it_is_missing()
    {
        ZeroPowerDoors.SimpleVoxOverride = _ => false;
        ZeroPowerDoors.BreakInOverride = _ => false;
        Assert.Empty(Said(() => Assert.False(ZeroPowerDoors.RefuseVoxOn(null, "the VOX field"))));

        const BindingFlags f = Any;
        var slices = (System.Collections.IList)typeof(FlexBase).GetField("mySlices", f)!.GetValue(_rig)!;
        var at = typeof(FlexBase).GetField("_TXVFO", f)!;
        object was = at.GetValue(_rig)!;
        slices.Add(null);
        at.SetValue(_rig, 0);
        try
        {
            Assert.True(_rig.HasTransmitSlice);   // positive control: a transmit slice is set
            Assert.Empty(Said(() => Assert.False(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX field"))));
        }
        finally { at.SetValue(_rig, was); slices.Clear(); }
        Assert.Empty(_answers);
    }

    /// <summary>
    /// Turning VOX off never asks: each door asks only on the way on, pinned
    /// below, and the box's way off writes with no question at all.
    /// </summary>
    [Fact]
    public void Turning_VOX_off_at_the_box_asks_nothing()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string src = File.ReadAllText(Path.Combine(dir!.FullName, "JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"));
        string off = src.Split('\n').Single(l => l.Contains("_voxCheck.Unchecked +=", StringComparison.Ordinal));
        // The whole line: a question anywhere in it would stand before the off.
        // Written in two halves, so the check that finds every wording key named
        // in the source does not read this copy of the line as a use of one.
        Assert.Equal("_voxCheck.Unchecked += (s, e) => ToggleRig(Lexicon" + ".Get(\"audio.fields.vox\"), v => { if (_rig != null) _rig.Vox = v; }, false);", off.Trim());
    }

    /// <summary>
    /// The three doors that turn VOX on ask before they write, each through
    /// the one VOX question (never the selected slice's mode), and the menu's
    /// says it after the menu closes.
    /// </summary>
    [Fact]
    public void The_three_VOX_doors_ask_before_they_write()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string Src(params string[] parts) =>
            File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray())).Replace("\r\n", "\n");
        Assert.Contains("if (newState == FlexBase.OffOnValues.on && ZeroPowerDoors.RefuseVoxOn(Rig, \"the VOX field\"))",
            Src("JJFlexWpf", "FreqOutHandlers.cs"), StringComparison.Ordinal);
        Assert.Contains("&& ZeroPowerDoors.RefuseVoxOn(Rig, \"the VOX menu\", afterMenu: true)) return;",
            Src("JJFlexWpf", "NativeMenuBar.cs"), StringComparison.Ordinal);
        Assert.Contains("if (ZeroPowerDoors.RefuseVoxOn(_rig, \"the VOX box\"))",
            Src("JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"), StringComparison.Ordinal);
        string doors = Src("JJFlexWpf", "ZeroPowerDoors.cs");
        Assert.Contains("try { return rig.VoxOnWouldTurnOnSimpleVox; }", doors, StringComparison.Ordinal);
        Assert.Contains("try { return rig.VoxOnWouldTurnOnBreakIn; }", doors, StringComparison.Ordinal);
        Assert.Contains("if (!WouldTurnOnSimpleVox(rig) && !WouldTurnOnBreakIn(rig)) return RefuseVoxWithNoTransmitSlice(rig, door, afterMenu);", doors, StringComparison.Ordinal);
    }

    /// <summary>
    /// The callsign refusal comes first at every door: each of the three asks
    /// <see cref="ZeroPowerDoors.RefuseVoxOn"/> before its own "tone running"
    /// refusal, and the menu's tone refusal is the setter's, which asks the
    /// callsign first too (pinned in Radios.Tests.CallsignGateTests).
    /// </summary>
    [Fact]
    public void Each_VOX_door_asks_the_callsign_before_the_tone()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string Src(params string[] parts) =>
            File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray())).Replace("\r\n", "\n");
        static void Before(string src, string first, string then)
        {
            int a = src.IndexOf(first, StringComparison.Ordinal);
            Assert.True(a >= 0, "not found: " + first);
            int b = src.IndexOf(then, a, StringComparison.Ordinal);
            Assert.True(b > a, then + " must come after " + first);
        }
        Before(Src("JJFlexWpf", "FreqOutHandlers.cs"), "ZeroPowerDoors.RefuseVoxOn(Rig, \"the VOX field\")",
            "(Rig.TxToneEngaged || Rig.TxReferenceArmed)");
        Before(Src("JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"), "ZeroPowerDoors.RefuseVoxOn(_rig, \"the VOX box\")",
            "if (_rig?.TxToneEngaged == true)");
        Before(Src("JJFlexWpf", "NativeMenuBar.cs"), "ZeroPowerDoors.RefuseVoxOn(Rig, \"the VOX menu\", afterMenu: true)",
            "ToggleDSP(\"VOX\", () => Rig.Vox, v => Rig.Vox = v);");
    }

    // ── #1306: the check turned off, its ruled default ────────────────────

    /// <summary>
    /// Off, every door lets the press through with no callsign and says
    /// nothing, and the test override is never even asked: the switch comes
    /// first, so no test can pass through the override without seeing it.
    /// Ruled by Noel 2026-11-24: off means "It just goes through".
    /// </summary>
    [Fact]
    public void With_the_check_off_every_door_lets_the_press_through_and_says_nothing()
    {
        FlexBase.CallsignCheckOn = false;
        int asked = 0;
        ZeroPowerDoors.NoCallsignOverride = rig => { asked++; return true; };   // no callsign at all

        Assert.Empty(Said(_controller.PttDown));
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _controller.KeyForCheck();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        _controller.EscapeUnlock();

        Assert.False(ZeroPowerDoors.RefuseTransmitPress(_rig, "a send"));
        Assert.False(ZeroPowerDoors.RefuseTunePress(_rig, "the tune carrier"));
        ZeroPowerDoors.SimpleVoxOverride = rig => true;
        Assert.False(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX field"));
        Assert.False(ZeroPowerDoors.RefuseNoCallsign(_rig, "Check your audio's start"));
        Assert.False(ZeroPowerDoors.NoCallsign(_rig));
        Assert.Empty(_answers);
        Assert.Equal(0, asked);

        // Positive control: turned on, the same press on the same controller is refused.
        FlexBase.CallsignCheckOn = true;
        Assert.Equal(new[] { NoCall }, Said(_controller.PttDown));
        Assert.True(asked > 0);
    }

    [Fact]
    public void A_rig_with_no_callsign_reader_keys_as_it_always_has()
    {
        ZeroPowerDoors.NoCallsignOverride = null;   // the real read: this rig was handed no reader
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
    }

    // ── Repair one: a send that joins a held transmission keys nothing ──────

    private void Transmitting(bool on) =>
        typeof(FlexBase).GetField("_Transmit", Any)!.SetValue(_rig, on);

    /// <summary>A real one-second recording in the (isolated) recordings folder.</summary>
    private static string Recording(string name)
    {
        Directory.CreateDirectory(RecordingStore.FolderPath);
        string path = RecordingStore.PathForName(name);
        using var writer = new WaveFileWriter(path, new WaveFormat(48000, 16, 1));
        float[] samples = Enumerable.Repeat(0.1f, 48000).ToArray();
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    /// <summary>
    /// Press a voice message key for a real recording, on a radio whose audio
    /// path says yes (an unconnected vendor radio, transmit audio from PC, as
    /// TuneDoorsTests builds it), with the radio's own microphone push to talk
    /// holding the carrier or not, and give back what was said.
    /// </summary>
    private List<string> PressAMessageKey(bool hardwarePushToTalkHeld, out bool sent)
    {
        var radioType = typeof(FlexBase).GetField("theRadio", Any)!.FieldType;
        object radio = Activator.CreateInstance(radioType, Any, null, new object[] { false }, null)!;
        radioType.GetField("_micInput", Any)!.SetValue(radio, "PC");
        if (hardwarePushToTalkHeld)
            radioType.GetField("_pttSource", Any)!.SetValue(radio, Flex.Smoothlake.FlexLib.PTTSource.Mic);
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, radio);
        typeof(FlexBase).GetField("_PCAudio", Any)!.SetValue(_rig, true);
        Assert.Equal("", _rig.TxTonePathTrouble);    // or the send never reaches its own start
        Assert.Equal(hardwarePushToTalkHeld, _rig.PttSourceIsHardware);

        string name = "callsign repair " + Guid.NewGuid().ToString("N");
        string path = Recording(name);
        bool boxWas = VoxSendBox.Ticked;
        try
        {
            VoxSendBox.Ticked = false;
            Transmitting(hardwarePushToTalkHeld);
            List<string> said = Said(() => VoiceMessageSender.Send(_rig, new CWMessageItem { Label = "CQ test", Audio = name }));
            sent = VoiceMessageSender.InFlight;
            return said;
        }
        finally
        {
            VoiceMessageSender.Stop();
            Transmitting(false);
            VoxSendBox.Ticked = boxWas;
            typeof(FlexBase).GetField("_PCAudio", Any)!.SetValue(_rig, false);
            typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Codex's blocker and the second checker's N2: with no callsign, the radio's
    /// own microphone push to talk (or footswitch) holding the carrier, and a
    /// voice message key pressed, the message joins that transmission. It keys
    /// nothing (VoiceMessageSend.Begin's already-transmitting branch starts the
    /// file and writes no key), and the ruling leaves the radio's own push to
    /// talk usable, so it is not refused. Before repair one the door asked the
    /// callsign question first and said "nothing was transmitted" over a live
    /// carrier.
    /// </summary>
    [Fact]
    public void A_voice_message_joining_a_hardware_push_to_talk_goes_out_with_no_callsign()
    {
        List<string> said = PressAMessageKey(hardwarePushToTalkHeld: true, out bool sent);
        Assert.DoesNotContain(NoCall, said);
        Assert.Empty(_answers);
        Assert.True(sent, "the message did not go out: " + string.Join(" | ", said));
        Assert.Contains(said, s => s.StartsWith("Sending CQ test", StringComparison.Ordinal));
    }

    // ── A send while an Audio Check holds the transmitter (#1532) ───────

    /// <summary>
    /// The carrier up is a check's, not the operator's: a message joining it
    /// went out in place of the voice being checked. Refused with the sentence
    /// Tune says there, and nothing starts. The control beside it is the same
    /// press on the operator's own push to talk, which still takes the message
    /// (<see cref="A_voice_message_joining_a_hardware_push_to_talk_goes_out_with_no_callsign"/>).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_voice_message_joins_a_held_transmission_unless_it_is_a_checks(bool checks)
    {
        _noCallsign = false;
        ZeroPowerDoors.CheckHoldsTransmitterOverride = rig => checks && ReferenceEquals(rig, _rig);
        try
        {
            List<string> said = PressAMessageKey(hardwarePushToTalkHeld: true, out bool sent);
            if (checks) Assert.Equal(new[] { NotDuringCheck }, said);
            else Assert.Contains(said, s => s.StartsWith("Sending CQ test", StringComparison.Ordinal));
            Assert.Equal(!checks, sent);
        }
        finally { ZeroPowerDoors.CheckHoldsTransmitterOverride = null; }
    }

    /// <summary>The recording sends' doors, both routes: through the box, and joining what is on the air.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_recording_is_not_sent_into_a_checks_transmission(bool slice)
    {
        _noCallsign = false;
        ZeroPowerDoors.CheckHoldsTransmitterOverride = rig => ReferenceEquals(rig, _rig);
        try
        {
            Transmitting(true);
            Assert.Equal(new[] { NotDuringCheck }, Said(() =>
            {
                if (slice) VoiceMessageSender.SendSliceRecording(_rig, SliceRecorderTarget.ActiveSlice);
                else VoiceMessageSender.SendComputerRecording(_rig, "x.flac", SendRoute.JoinTransmission);
            }));
            Assert.False(VoiceMessageSender.InFlight);
        }
        finally
        {
            VoiceMessageSender.Stop();
            Transmitting(false);
            ZeroPowerDoors.CheckHoldsTransmitterOverride = null;
        }
    }

    [Fact]
    public void A_check_that_started_during_decode_refuses_the_message_without_a_start_receipt()
    {
        _noCallsign = false;
        int reads = 0;
        ZeroPowerDoors.CheckHoldsTransmitterOverride = rig => ReferenceEquals(rig, _rig) && ++reads > 1;
        try
        {
            var said = PressAMessageKey(true, out bool sent);
            Assert.False(sent);
            Assert.Equal(new[] { NotDuringCheck }, said);
        }
        finally { ZeroPowerDoors.CheckHoldsTransmitterOverride = null; }
    }

    private static string NotDuringCheck => Lexicon.Get("audio.tune.not_during_check");

    /// <summary>
    /// The refusal stays where the send would key: the same press, the same
    /// recording, the radio receiving.
    /// </summary>
    [Fact]
    public void A_voice_message_that_would_key_is_still_refused_with_no_callsign()
    {
        List<string> said = PressAMessageKey(hardwarePushToTalkHeld: false, out bool sent);
        Assert.Equal(new[] { NoCall }, said);
        Assert.Equal(new[] { "callsign: a message key" }, _answers);
        Assert.False(sent);
    }

    /// <summary>
    /// Only a radio READ as transmitting is a join; anything else, the send
    /// door asks about the callsign.
    /// </summary>
    [Fact]
    public void Only_a_radio_read_as_transmitting_is_a_join()
    {
        Transmitting(false);
        Assert.False(VoiceMessageSender.JoinsAHeldTransmission(_rig));
        Transmitting(true);
        try { Assert.True(VoiceMessageSender.JoinsAHeldTransmission(_rig)); }
        finally { Transmitting(false); }
    }

    /// <summary>
    /// The same class at the recording sends' first door (a slice recording
    /// sent, a computer recording sent through the box): under a held
    /// transmission the box joins it, so the callsign is not asked there; with
    /// the radio receiving it is. The box asks again at its own key, before
    /// anything keys, so a transmission that ends while it waits is refused
    /// there.
    /// </summary>
    [Fact]
    public void A_recording_send_joining_a_held_transmission_is_not_asked_about_the_callsign()
    {
        try
        {
            Transmitting(true);
            List<string> joining = Said(() => VoiceMessageSender.SendSliceRecording(_rig, SliceRecorderTarget.ActiveSlice));
            Assert.DoesNotContain(NoCall, joining);
            Assert.Empty(_answers);
            VoiceMessageSender.Stop();

            Transmitting(false);
            Assert.Equal(new[] { NoCall }, Said(() => VoiceMessageSender.SendSliceRecording(_rig, SliceRecorderTarget.ActiveSlice)));
            Assert.Equal(new[] { "callsign: a recording send" }, _answers);
            Assert.False(VoiceMessageSender.InFlight);
        }
        finally
        {
            VoiceMessageSender.Stop();
            Transmitting(false);
        }
    }
}
