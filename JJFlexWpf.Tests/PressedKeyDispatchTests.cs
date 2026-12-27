using System;
using System.Linq;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The key named at Chatty (#778), through the one dispatch every key of the
/// key table and of a live layer takes. Windowless: every test asserts it.
/// </summary>
public sealed class PressedKeyDispatchTests : IDisposable
{
    private readonly VerbosityLevel _before = ScreenReaderOutput.CurrentVerbosity;
    private readonly FlexBase _rig;
    private readonly KeyCommands _commands;

    public PressedKeyDispatchTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _commands = new KeyCommands(new KeyCommandContext { GetRigControl = () => _rig, GetPower = () => true }, setDefault: true);
        PressedKeyName.ResetForTest();
        PressedKeyName.InUse = true;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose()
    {
        PressedKeyName.ResetForTest();
        ScreenReaderOutput.CurrentVerbosity = _before;
        _commands.LiveValueLayer?.Drop();
        _rig.Dispose();
    }

    private static string Last => ScreenReaderOutput.RecentMessages.First();

    [Fact]
    public void In_a_layer_the_key_is_named_in_front_of_its_result_at_Chatty_and_not_at_Terse()
    {
        _commands.EnterAudioLayer(onPan: false);
        Assert.True(_commands.DoCommand(Keys.X));
        Assert.StartsWith("X, ", Last);
        Assert.DoesNotContain("X, X", Last);

        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        Assert.True(_commands.DoCommand(Keys.M));
        Assert.False(Last.StartsWith("M, ", StringComparison.Ordinal), Last);
    }

    [Fact]
    public void A_flat_key_is_named_too_and_the_JJ_key_and_a_layers_door_are_not()
    {
        Assert.True(_commands.DoCommand(Keys.J | Keys.Control));
        Assert.Equal(Lexicon.Get("leader.armed"), Last);
        Assert.True(_commands.DoCommand(Keys.A));                // the audio layer's door
        Assert.False(Last.StartsWith("A, ", StringComparison.Ordinal), Last);
        _commands.LiveValueLayer!.Drop();

        PressedKeyName.ResetForTest();
        PressedKeyName.InUse = true;
        Assert.True(_commands.DoCommand(Keys.J | Keys.Control));
        Assert.True(_commands.DoCommand(Keys.Escape));
        Assert.StartsWith("Escape, ", Last);
    }

    [Fact]
    public void A_key_that_says_nothing_has_its_name_said_alone()
    {
        ScreenReaderOutput.Speak("before", true);
        PressedKeyName.Press("F7");
        var until = DateTime.UtcNow.AddSeconds(10);
        while (Last != "F7" && DateTime.UtcNow < until) System.Threading.Thread.Sleep(50);
        Assert.Equal("F7", Last);
    }

    [Fact]
    public void The_name_goes_out_on_every_ordinary_road_and_never_on_an_urgent_sentence()
    {
        PressedKeyName.Press("A");
        ScreenReaderOutput.Speak("one", VerbosityLevel.Terse, true);
        Assert.Equal("A, one", Last);
        PressedKeyName.Press("B");
        ScreenReaderOutput.Speak("two", true);
        Assert.Equal("B, two", Last);
        PressedKeyName.Press("C");
        ScreenReaderOutput.Speak("three", SpeechIntent.Interrupt);
        Assert.Equal("C, three", Last);
        PressedKeyName.Press("D");
        ScreenReaderOutput.Speak("Transmit cut", SpeechIntent.Urgent, VerbosityLevel.Critical);
        Assert.Equal("Transmit cut", Last);
        ScreenReaderOutput.Silence();
    }

    [Fact]
    public void A_key_the_table_does_not_know_is_not_named()
    {
        Assert.False(_commands.DoCommand(Keys.F24));
        ScreenReaderOutput.Speak("something else", true);
        Assert.Equal("something else", Last);
    }
}
