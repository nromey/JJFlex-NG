using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1515: with the shortest lock limit the first and second transmit warnings
/// come seconds apart, so the second cuts the first, and the speech arbiter then
/// said the first again after it: out of order, and no longer true. A later
/// warning now replaces an earlier one, by the subject the last warning and the
/// cut already share. The held key's warnings go through the same two methods.
/// </summary>
/// <remarks>
/// <para>Speech goes through the real <see cref="ScreenReaderOutput"/> and its
/// real arbiter, with render off (<see cref="QuietRun"/>) and the transcript
/// read back. The diverted reader reports nothing, so a sentence cut at once is
/// one the arbiter believes unheard, which is the bench's case.</para>
/// <para><b>How "it is not said again" is shown.</b> Another queued sentence is
/// put behind the first warning and cut by the same later one. The arbiter
/// says a cut backlog again in order, so once that sentence has come back, the
/// first warning would have come back before it.</para>
/// <para><b>Desk safety.</b> No window: an MTA thread, asserted. Chirps and
/// push-to-talk speech are off, and the rig is an unconnected
/// <see cref="FlexBase"/>.</para>
/// </remarks>
[Collection("TuneDoors")]
public sealed class EarlierTransmitWarningReplacedTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Behind = "A sentence queued behind the first warning";

    private readonly string _path = Path.Combine(Path.GetTempPath(), "jjflex-warnings-" + Guid.NewGuid().ToString("N") + ".jsonl");
    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly PttSafetyController _controller;
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public EarlierTransmitWarningReplacedTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Lexicon.Load(Lexicon.Partitions);
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _path);
        Assert.False(OutputChannelRecorder.RenderEnabled, "Refusing: render is on");
        SpeechStateReset.Now();
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { TimeoutSeconds = 10, ChirpEnabled = false, SpeechEnabled = false });
        _controller.ToggleLock();   // the transmission the warnings are about
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
    }

    public void Dispose()
    {
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        _rig.Dispose();
        SpeechStateReset.Now();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        OutputChannelRecorder.Configure(render: false, record: false);
        try { File.Delete(_path); } catch { }
    }

    private void Warn(string which, bool held)
    {
        var m = typeof(PttSafetyController).GetMethod(which, Any);
        Assert.True(m != null, "production method PttSafetyController." + which + " is missing");
        m!.Invoke(_controller, new object[] { held });
    }

    private List<string> Spoken()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech" && !e.GetProperty("gated").GetBoolean())
            .Select(e => e.GetProperty("text").GetString()!).ToList();
    }

    private int Times(string text) => Spoken().Count(t => t == text);

    private static string First(bool held) => Lexicon.Get(held ? "audio.ptt.hold_limit_approaching" : "audio.ptt.timeout_approaching");
    private static string Second(bool held) => Lexicon.Get(held ? "audio.ptt.hold_limit_soon" : "audio.ptt.timeout_soon");

    /// <summary>Wait until the backlog a later sentence cut has been said again.</summary>
    private void TheCutBacklogComesBack() =>
        Assert.True(SpinWait.SpinUntil(() => Times(Behind) >= 2, 10_000),
            "positive control: the arbiter never said the cut backlog again. Spoken: " + string.Join(" | ", Spoken()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_second_warning_replaces_a_first_one_it_cut(bool held)
    {
        Warn("SoundWarning1", held);
        ScreenReaderOutput.Speak(Behind, VerbosityLevel.Critical);
        Warn("SoundWarning2", held);
        Assert.Equal(1, Times(Second(held)));

        TheCutBacklogComesBack();
        Assert.Equal(1, Times(First(held)));
        Assert.Equal(1, Times(Second(held)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_first_warning_cut_by_anything_else_is_still_said_again(bool held)
    {
        // It was not heard and it is still true: replacing it is for a later warning only.
        Warn("SoundWarning1", held);
        ScreenReaderOutput.Speak(Behind, VerbosityLevel.Critical);
        ScreenReaderOutput.Speak("a field's answer to a key", VerbosityLevel.Critical, true);

        TheCutBacklogComesBack();
        Assert.Equal(2, Times(First(held)));
    }

    [Fact]
    public void A_first_warning_is_not_said_again_once_its_transmission_is_over()
    {
        Warn("SoundWarning1", false);
        ScreenReaderOutput.Speak(Behind, VerbosityLevel.Critical);
        ScreenReaderOutput.Speak("a field's answer to a key", VerbosityLevel.Critical, true);
        _controller.EscapeUnlock();   // the operator ended it before the backlog came back
        Assert.False(_controller.IsTransmitting);

        TheCutBacklogComesBack();
        Assert.Equal(1, Times(First(false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_time_between_them_both_warnings_are_said_whole_and_once(bool held)
    {
        // At an ordinary limit the first has been heard out before the second
        // comes: nothing cuts it, and nothing is said twice.
        Warn("SoundWarning1", held);
        Assert.Equal(1, Times(First(held)));
        SpeechStateReset.Now();   // the reader has finished it
        Warn("SoundWarning2", held);
        Thread.Sleep(1500);         // past the arbiter's settle window
        Assert.Equal(new[] { First(held), Second(held) },
            Spoken().Where(t => t == First(held) || t == Second(held)));
    }
}
