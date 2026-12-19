using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Flex.Smoothlake.FlexLib;
using JJPortaudio;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// While a transmit refusal applies, this computer's microphone is not sent to
/// the radio (#1385, ruled by Noel 2026-12-11 14:55, option 1): with the
/// callsign check on and no callsign, no microphone frame reaches the radio's
/// transmit stream; a callsign entered, or the check turned off, lets them
/// through again with no reconnect; capture and receive audio carry on.
/// </summary>
/// <remarks>
/// <para>Runs the real <c>sendOpusInput</c>, the one place encoded transmit
/// frames go to the radio, on a real <see cref="FlexBase"/> holding a real
/// FlexLib <see cref="TXRemoteAudioStream"/>. That stream counts every byte it
/// is handed before it tries the network (there is none here, and FlexLib
/// catches the failure), so its count is "frames sent to the radio".</para>
/// <para>The callsign in these tests is the conventional placeholder N0CALL.
/// The check is one process-wide static, so this class shares
/// <see cref="RadioConfigStaticsCollection"/> with every other class that sets
/// it.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class MicFrameHoldTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(MicFrameHoldTests));
    private readonly CallsignCheckScope _check = new(on: true);
    public void Dispose()
    {
        _check.Dispose();
        _scope.Dispose();
    }

    private const string FakeCall = "N0CALL";
    private static readonly byte[] Frame = MicHoldStation.Frame;

    /// <summary>A rig whose callsign is <see cref="Call"/>, counting its reads
    /// and the thread of each.</summary>
    /// <remarks>A primary constructor, so <see cref="Call"/> holds the starting
    /// callsign BEFORE the base constructor hands the source in and takes the
    /// first reading (#1407).</remarks>
    private sealed class Station(string call = "", bool provider = true, bool handSourceIn = true)
        : MicHoldStation(null, provider, handSourceIn)
    {
        internal string Call = call;
        internal int CallsignReads;
        internal readonly System.Collections.Generic.List<int> ReadThreads = new();
        internal Func<int, string>? OnRead;

        protected override string ReadCallsign()
        {
            CallsignReads++;
            ReadThreads.Add(Environment.CurrentManagedThreadId);
            return OnRead != null ? OnRead(CallsignReads) : Call;
        }
    }

    // ── The hold ────────────────────────────────────────────────────────

    [Fact]
    public void With_the_check_on_and_no_callsign_no_microphone_frame_reaches_the_radio()
    {
        using var s = new Station();
        s.Send(10);
        Assert.Equal(0, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_a_callsign_every_microphone_frame_reaches_the_radio()
    {
        using var s = new Station(FakeCall);
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_the_check_off_the_hold_never_engages_even_with_no_callsign()
    {
        FlexBase.CallsignCheckOn = false;   // the ruled default (#1306); the scope puts it back
        using var s = new Station();
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_no_callsign_provider_installed_nothing_is_held()
    {
        using var s = new Station(provider: false);
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void With_a_gate_installed_but_no_callsign_source_handed_in_the_microphone_is_held()
    {
        // #1407: nothing to read reads as missing, the hold's safe side. The
        // control is the test above it with a callsign: the same station with
        // the source handed in and a callsign sends every frame.
        var was = FlexBase.MicHoldCallsignSource;
        FlexBase.MicHoldCallsignSource = null;
        try
        {
            using var s = new Station(FakeCall, handSourceIn: false);
            s.Send(10);
            Assert.Equal(0, s.BytesToRadio);
            Assert.Equal(0, s.CallsignReads);
        }
        finally { FlexBase.MicHoldCallsignSource = was; }
    }

    [Fact]
    public void A_callsign_reading_that_throws_holds_the_microphone_until_a_reading_succeeds()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));   // positive control: admitted with a callsign

        s.OnRead = n => throw new ArgumentOutOfRangeException("index", "the list changed under the read");
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(0, s.SendAndCount(5));                  // unreadable reads as missing: held

        s.OnRead = null;
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));   // a reading that succeeds lets it through again
    }

    [Fact]
    public void The_send_never_reads_the_callsign_on_its_own_thread()
    {
        // #1407: the audio thread reads one flag the last notice left; the
        // callsign itself is read only on the thread that raised the notice.
        using var s = new Station();
        int testThread = Environment.CurrentManagedThreadId;

        int SendOnAnotherThread()
        {
            int bytes = -1;
            var audio = new System.Threading.Thread(() => bytes = s.SendAndCount(5));
            audio.Start();
            audio.Join();
            return bytes;
        }

        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(0, SendOnAnotherThread());                   // held: no callsign
        s.Call = FakeCall;
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread());    // admitted: the notice's reading reached the send

        Assert.Equal(3, s.CallsignReads);                         // handed in, then two notices; no read per send
        Assert.All(s.ReadThreads, t => Assert.Equal(testThread, t));
    }

    // ── Release, with no reconnect ──────────────────────────────────────

    [Fact]
    public void Entering_a_callsign_releases_the_microphone_at_the_operator_lists_notice()
    {
        using var s = new Station();
        s.Send(5);
        Assert.Equal(0, s.BytesToRadio);

        // What the operator list does when the current operator is saved with a
        // callsign (PersonalData.reportEvent; pinned below).
        s.Call = FakeCall;
        FlexBase.NoteTransmitRefusalMayHaveChanged();

        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Turning_the_check_off_releases_the_microphone_with_no_other_step()
    {
        using var s = new Station();
        s.Send(5);
        Assert.Equal(0, s.BytesToRadio);

        // The switch's own setter is the notice (Settings, the turn-off button,
        // the connect push all write it).
        FlexBase.CallsignCheckOn = false;

        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Turning_the_check_on_engages_the_hold_mid_session()
    {
        FlexBase.CallsignCheckOn = false;
        using var s = new Station();
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);

        FlexBase.CallsignCheckOn = true;
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void The_callsign_is_read_once_per_notice_not_once_per_frame()
    {
        using var s = new Station();
        Assert.Equal(1, s.CallsignReads);   // handing the source in takes the first reading
        s.Send(50);
        Assert.Equal(1, s.CallsignReads);
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        s.Send(50);
        Assert.Equal(2, s.CallsignReads);
    }

    [Fact]
    public void A_reading_overtaken_by_a_later_notice_never_puts_the_older_answer_back()
    {
        // The lost-notice race (the Opus check's N1), where the reading now
        // lives (#1407): the operator saves a callsign while an earlier
        // notice's reading is still in progress and has seen the old, blank
        // one. The later reading lands first; the earlier one, finishing
        // after it, must not overwrite it, or the stale answer would stand
        // until some later, unrelated notice.
        using var s = new Station();
        s.OnRead = n =>
        {
            if (n != 2) return s.Call;
            s.Call = FakeCall;                            // the save lands...
            FlexBase.NoteTransmitRefusalMayHaveChanged(); // ...and says so, reading FakeCall
            return "";                                    // but this earlier reading saw the old value
        };

        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(3, s.CallsignReads);                   // positive control: both readings ran, nested
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));  // the later reading stands: admitted
    }

    // ── Only the microphone's frames ────────────────────────────────────

    [Fact]
    public void A_frame_made_while_the_test_tone_is_engaged_is_not_held_and_the_microphone_is_held_again_after()
    {
        using var s = new Station();
        s.Tone.Start();
        Assert.True(s.Tone.Engaged, "positive control: the tone engaged");
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);

        s.Tone.Stop();   // its release ramp brings the microphone back in: held
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    // ── Capture carries on (#565) ───────────────────────────────────────

    [Fact]
    public void Local_capture_metering_and_the_sent_audio_tap_keep_receiving_samples_during_the_hold()
    {
        using var s = new Station();
        int tapped = 0, encoded = 0;
        var meter = new LufsMeter();
        var pipeline = new TxFramePipeline
        {
            Meter = meter,
            Encode = b => { encoded++; return Frame; },
            Handler = s.SendAsHandler,
        };
        pipeline.BeforeEncode += (b, n, r) => tapped++;

        Assert.False(meter.HasRecentData, "positive control: the meter has measured nothing yet");
        var buffer = new float[480];
        for (int i = 0; i < 20; i++)
        {
            for (int j = 0; j < buffer.Length; j++) buffer[j] = 0.25f * (float)Math.Sin(j * 0.1);
            pipeline.Emit(buffer, buffer.Length, 24000);
        }

        Assert.True(meter.HasRecentData, "the loudness meter stopped measuring during the hold");
        Assert.Equal(20, tapped);
        Assert.Equal(20, encoded);
        Assert.Equal(0, s.BytesToRadio);
    }

    // ── Where the hold lives, and where the notices come from ───────────

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine(FlexBasePartials.RepoRoot(), Path.Combine(parts)));

    [Fact]
    public void The_hold_is_asked_at_exactly_one_place_the_send_and_never_on_the_receive_path()
    {
        int calls = 0;
        foreach (var (path, text) in FlexBasePartials.Files())
        {
            if (path.EndsWith("FlexBase.MicFrameHold.cs", StringComparison.Ordinal)) continue;
            calls += Regex.Matches(text, @"\bMicFrameHeld\(\)").Count;
        }
        Assert.Equal(1, calls);

        string remote = Source("Radios", "FlexBase.RemoteAudio.cs");
        Match send = Regex.Match(remote, @"private void sendOpusInput\(byte\[\] data\)\s*\{\s*if \(MicFrameHeld\(\)\) return;");
        Assert.True(send.Success, "the hold must be the first line of sendOpusInput");
    }

    [Fact]
    public void The_hold_never_stops_the_capture_or_touches_receive_audio()
    {
        string hold = Source("Radios", "FlexBase.MicFrameHold.cs");
        foreach (string forbidden in new[] { "stopOpusInputChannel", "opusOutputChannel", "PortAudioStream",
                                             "TXInhibit", "SimpleVOXEnable", "Vox =" })
            Assert.DoesNotContain(forbidden, hold, StringComparison.Ordinal);
    }

    [Fact]
    public void The_application_hands_the_hold_its_callsign_source_once_the_operator_list_exists()
    {
        // #1407: the same reading the doors use, handed in right after the
        // list is built, so every notice the list raises can read it.
        string globals = Source("globals.vb");
        int built = globals.IndexOf("Operators = New PersonalData(BaseConfigDir)", StringComparison.Ordinal);
        int handed = globals.IndexOf("Radios.FlexBase.MicHoldCallsignSource = AddressOf currentOperatorCallsign", StringComparison.Ordinal);
        Assert.True(built > 0, "positive control: the operator list is built in globals.vb");
        Assert.True(handed > built, "the callsign source must be handed in after the operator list exists");
        Assert.Equal(1, Regex.Matches(globals, @"MicHoldCallsignSource\s*=").Count);
    }

    [Fact]
    public void The_hold_itself_never_asks_the_operator_list_or_the_rigs_provider_for_the_callsign()
    {
        string hold = Source("Radios", "FlexBase.MicFrameHold.cs");
        Match reason = Regex.Match(hold, @"internal string MicHoldReason\(\)\s*\{(?<body>.*?)\n        \}", RegexOptions.Singleline);
        Assert.True(reason.Success, "positive control: MicHoldReason was found");
        string body = Regex.Replace(reason.Groups["body"].Value, @"//[^\n]*", "");
        Assert.DoesNotContain("OperatorCallsignMissing", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CallsignMissing(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetOperatorCallsign(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetOperatorCallsign?.Invoke", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Fix_tools_quiet_callsign_question_refuses_when_it_cannot_be_answered()
    {
        // #1407: its catch said "a callsign is present", the sending side.
        // OperatorCallsignMissing does not throw today, so no behaviour test
        // can reach this catch; the line is pinned instead.
        string fixer = Source("Radios", "ChainChecks", "FixerTransmitAudioBoundary.cs");
        Match quiet = Regex.Match(fixer, @"private static bool CallsignMissingSilently\(FlexBase rig\)\s*\{(?<body>.*?)\n        \}", RegexOptions.Singleline);
        Assert.True(quiet.Success, "positive control: CallsignMissingSilently was found");
        string body = Regex.Replace(quiet.Groups["body"].Value, @"//[^\n]*", "");
        Assert.Contains("try { return rig.OperatorCallsignMissing; } catch { return true; }", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_operator_list_tells_the_hold_when_the_operator_changes_or_is_edited()
    {
        string data = Source("PersonalData.vb");
        Match currentId = Regex.Match(data,
            @"Public Property CurrentID As Integer.*?Set\(value As Integer\)(?<body>.*?)End Set", RegexOptions.Singleline);
        Assert.True(currentId.Success);
        Assert.Contains("Radios.FlexBase.NoteTransmitRefusalMayHaveChanged()", currentId.Groups["body"].Value, StringComparison.Ordinal);

        Match report = Regex.Match(data, @"Friend Sub reportEvent\(\)(?<body>.*?)End Sub", RegexOptions.Singleline);
        Assert.True(report.Success);
        Assert.Contains("Radios.FlexBase.NoteTransmitRefusalMayHaveChanged()", report.Groups["body"].Value, StringComparison.Ordinal);
    }
}

/// <summary>
/// A real <see cref="FlexBase"/> holding a real FlexLib
/// <see cref="TXRemoteAudioStream"/>, with the production <c>sendOpusInput</c>
/// bound for a test to call as the audio callback does (#1385). The stream
/// counts every byte it is handed before it tries the network (there is none
/// here, and FlexLib catches the failure), so its count is "bytes sent to the
/// radio".
/// </summary>
internal class MicHoldStation : IDisposable
{
    internal static readonly byte[] Frame = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

    internal readonly FlexBase Rig;
    internal readonly TXRemoteAudioStream Tx = new TXRemoteAudioStream(null);
    private readonly Func<string>? _callsign;
    private readonly Action<byte[]> _send;
    private readonly bool _handedSourceIn;
    private readonly Func<string>? _sourceBefore;

    /// <param name="callsign">Where the operator's callsign is read, or null to
    /// use <see cref="ReadCallsign"/>.</param>
    /// <param name="provider">False: no callsign provider installed at all.</param>
    /// <param name="handSourceIn">Also hand the same reading to the hold as
    /// <see cref="FlexBase.MicHoldCallsignSource"/>, as the application does at
    /// start (#1407), which takes the first reading; put back on dispose.</param>
    internal MicHoldStation(Func<string>? callsign, bool provider = true, bool handSourceIn = true)
    {
        _callsign = callsign;
        var parms = new FlexBase.OpenParms { ProgramName = "JJFlexTests", StationName = "MicFrameHold" };
        if (provider) parms.GetOperatorCallsign = () => _callsign != null ? _callsign() : ReadCallsign();
        if (provider && handSourceIn)
        {
            _handedSourceIn = true;
            _sourceBefore = FlexBase.MicHoldCallsignSource;
            FlexBase.MicHoldCallsignSource = parms.GetOperatorCallsign;
        }
        Rig = new FlexBase(parms);
        typeof(FlexBase).GetField("opusInputChannel", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(Rig, new FlexBase.audioChannelData(Tx, "MicHoldStation"));
        var m = typeof(FlexBase).GetMethod("sendOpusInput", BindingFlags.Instance | BindingFlags.NonPublic)!;
        _send = (Action<byte[]>)Delegate.CreateDelegate(typeof(Action<byte[]>), Rig, m);
    }

    protected virtual string ReadCallsign() => "";

    /// <summary>The production send, as the audio callback calls it.</summary>
    internal void Send(int frames = 5)
    {
        for (int i = 0; i < frames; i++) _send(Frame);
    }

    /// <summary>Send <paramref name="frames"/> and return how many bytes reached the radio's stream.</summary>
    internal int SendAndCount(int frames = 5)
    {
        int before = BytesToRadio;
        Send(frames);
        return BytesToRadio - before;
    }

    internal Audio.OpusCallback SendAsHandler => d => _send(d);

    /// <summary>Bytes handed to the radio's transmit stream so far.</summary>
    internal int BytesToRadio =>
        (int)typeof(TXRemoteAudioStream).GetField("_byteSumTX", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Tx)!;

    internal TxToneGenerator Tone =>
        (TxToneGenerator)typeof(FlexBase).GetField("txToneGen", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Rig)!;

    /// <summary>The process-wide notice counter, read for positive controls.</summary>
    internal static int Notices =>
        (int)typeof(FlexBase).GetField("_transmitRefusalNotices", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

    public void Dispose()
    {
        Rig.Dispose();
        if (_handedSourceIn) FlexBase.MicHoldCallsignSource = _sourceBefore;
    }
}
