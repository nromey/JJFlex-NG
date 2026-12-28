using System.IO;
using System.Reflection;
using System.Text.Json;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1546: a 60 meter channel step interrupts, on both roads out of
/// <see cref="MainWindow.SixtyMeterChannelNavigate"/>. Queued, its sentence was
/// withdrawn with the one the key press had just cut short: 13 of 30 presses
/// were never said on 2026-12-27.
/// </summary>
/// <remarks>
/// Windowless, on <see cref="TuningDoorTargetTests.Station"/>; the intent is
/// read from the recorder's transcript, which renders nothing. That an
/// interrupting step survives the reader's own cancel is asserted in
/// Radios.Tests' PacedSpeechDeliveryTests.
/// </remarks>
public sealed class SixtyMeterStepSpeechTests : IDisposable
{
    private readonly string _transcript = Path.Combine(Path.GetTempPath(), "jjflex-60m-step-" + Guid.NewGuid().ToString("N") + ".jsonl");
    private readonly TuningDoorTargetTests.Station _s;
    private readonly VerbosityLevel _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
    private const string Warning = "Transmit stopped.";

    public SixtyMeterStepSpeechTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _s = new TuningDoorTargetTests.Station(split: false);
        typeof(MainWindow).GetField("_radioPowerOn", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_s.Main, true);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        SpeechStateReset.Now();
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _transcript);
    }

    public void Dispose()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        SpeechStateReset.Now();
        _s.Dispose();
        try { File.Delete(_transcript); } catch { }
    }

    [Theory]
    [InlineData("USB")]   // the plain arrival
    [InlineData("LSB")]   // the mode changes, so SixtyMeterModeDelivery says it
    public void A_channel_step_interrupts_the_step_before_it(string mode)
    {
        try { _s.Slices[0].StatusUpdate("mode=" + mode); } catch (Exception) { /* no filter adapter in the fixture */ }

        _s.Main.SixtyMeterChannelNavigate(+1);
        var e = Assert.Single(Said());
        Assert.Contains("Channel 2", e.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(mode == "LSB", e.GetProperty("text").GetString()!.Contains("switching to USB", StringComparison.Ordinal));
        Assert.Equal("Interrupt", e.GetProperty("intent").GetString(), ignoreCase: true);
    }

    /// <summary>A step on either road leaves a transmit warning or a transmit refusal whole (repair round 1).</summary>
    [Theory]
    [InlineData("USB", true)]
    [InlineData("LSB", true)]
    [InlineData("USB", false)]
    [InlineData("LSB", false)]
    public void A_channel_step_does_not_cut_a_transmit_warning_or_refusal(string mode, bool warning)
    {
        try { _s.Slices[0].StatusUpdate("mode=" + mode); } catch (Exception) { /* no filter adapter in the fixture */ }
        ScreenReaderOutput.Speak(Warning, warning ? Radios.Speech.SpeechIntent.Urgent : Radios.Speech.SpeechIntent.Interrupt,
            VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.TransmitKeyRefused);

        _s.Main.SixtyMeterChannelNavigate(+1);
        Assert.Equal(Warning, Assert.Single(Said()).GetProperty("text").GetString());
    }

    private JsonElement[] Said()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        return File.ReadAllLines(_transcript).Select(l => JsonDocument.Parse(l).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "speech").ToArray();
    }
}
