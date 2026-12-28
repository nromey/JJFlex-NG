using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using JJPortaudio;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1567: a send whose recording cannot start, because something else already
/// replaces the microphone, says which. The sender asks the same questions at its
/// doors, but the recording is loaded after them, and one that became true
/// meanwhile was refused without a word. Three states, asked in the sender's order:
/// in the silence after a reference recording's end the reference still reads
/// armed, and "armed" would be untrue there.
/// </summary>
/// <remarks>
/// The real <see cref="FlexBase"/> on the vendor radio fixture, the reference armed
/// by its own arm and run off its end as the audio thread runs it. Speech is read
/// from the transcript with render off, set here rather than relied on.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class SendRefusedBySourceSaysWhyTests : IDisposable
{
    private const int Rate = 48000;
    private readonly RadioConfigStaticsScope _scope = new(nameof(SendRefusedBySourceSaysWhyTests));
    private readonly string _path = Path.Combine(Path.GetTempPath(), "jjflex-send-refused-" + Guid.NewGuid().ToString("N") + ".jsonl");
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
    private readonly RigOnVendorRadio _f = new("send-refused");

    public SendRefusedBySourceSaysWhyTests()
    {
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _path);
        Assert.False(OutputChannelRecorder.RenderEnabled, "Refusing: render is on");
        ScreenReaderOutput.ResetTransientSpeechStateForTest();
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;   // the operator's Off
        _f.AddOwnSlice(0, 14.25, "USB");
        Field(_f.Rig, "_IsConnected", true);
        _f.Rig.q.MainLoop = true;
    }

    public void Dispose()
    {
        _f.Rig.TxFileStop();
        _f.Dispose();
        ScreenReaderOutput.ResetTransientSpeechStateForTest();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        OutputChannelRecorder.Configure(render: false, record: false);
        _scope.Dispose();
        try { File.Delete(_path); } catch { }
    }

    private static float[] Samples(float level = 0.4f)
    {
        var s = new float[Rate / 5];
        Array.Fill(s, level);
        return s;
    }

    private string[] Spoken()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech" && !e.GetProperty("gated").GetBoolean())
            .Select(e => e.GetProperty("text").GetString()!).ToArray();
    }

    /// <summary>The reference armed by its own arm; VOX is off, so nothing is waited for.</summary>
    private void ReferenceArmed()
    {
        _f.Rig.TxFilePlayer.Load(Samples(), Rate, "reference");
        Assert.True(_f.Rig.TxReferenceStartAsync().GetAwaiter().GetResult(), "control: the reference armed");
        Assert.True(_f.Rig.TxReferenceArmed);
        Assert.False(_f.Rig.TxReferenceEndSilenceHeld);
    }

    private void ReferenceInTheSilenceAfterItsEnd()
    {
        ReferenceArmed();
        for (int i = 0; i < 400 && !_f.Rig.TxReferenceEndSilenceHeld; i++)
            _f.Rig.TxFilePlayer.Process(new float[960], 960, Rate);
        Assert.True(_f.Rig.TxReferenceEndSilenceHeld, "control: the reference ran off its end");
        Assert.True(_f.Rig.TxReferenceArmed, "control: it still reads armed, which is why the silence is asked first");
    }

    private void AnotherRecordingGoingOut()
    {
        _f.Rig.TxFilePlayer.Load(Samples(), Rate, "the first send");
        _f.Rig.TxFileStart();
        Assert.True(_f.Rig.TxFilePlaying);
        Assert.False(_f.Rig.TxReferenceArmed);
    }

    [Theory]
    [InlineData("silence", "audio.check.reference_end_silence_busy", false)]
    [InlineData("armed", "audio.check.reference_already_armed", false)]
    [InlineData("playing", "audio.check.send_already_playing", false)]
    [InlineData("armed", "audio.check.reference_already_armed", true)]
    public void A_send_refused_because_something_else_replaces_the_microphone_says_which_once(string state, string sentence, bool vox)
    {
        if (state == "silence") ReferenceInTheSilenceAfterItsEnd();
        else if (state == "armed") ReferenceArmed();
        else AnotherRecordingGoingOut();
        string loaded = _f.Rig.TxFilePlayer.ContentName;
        int before = Spoken().Length;

        Assert.False(_f.Rig.TryStartSendFile(vox, Samples(), Rate, "the next send"));

        Assert.Equal(new[] { Lexicon.Get(sentence) }, Spoken().Skip(before).ToArray());
        Assert.Equal(loaded, _f.Rig.TxFilePlayer.ContentName);   // what is going out is left alone
    }

    [Fact]
    public void Control_a_send_with_nothing_in_the_way_starts_and_says_nothing()
    {
        int before = Spoken().Length;
        Assert.True(_f.Rig.TryStartSendFile(false, Samples(), Rate, "a send"));
        Assert.Equal("a send", _f.Rig.TxFilePlayer.ContentName);
        Assert.Empty(Spoken().Skip(before));
    }
}
