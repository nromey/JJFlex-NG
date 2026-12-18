using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: two Deletes are a double press only with no other
/// key between them (design 4.6), and "between" is every key that reaches
/// the slice row, whoever takes it: the slice row's own keys (Page Down
/// says where pan went), a window hook or the command registry, as well as
/// the field.
/// </summary>
/// <remarks>
/// The Codex check of 2026-12-18 found the break recorded only inside the
/// Frequency field's handler, after the slice row's keys and long after the
/// window's: Delete, Page Down, Delete cleared the field. Keys are routed to
/// the real text box as the input system routes them
/// (<see cref="FrequencyRowRig.Route"/>), so the row's handlers and the
/// window's wiring are the production ones. Windowless.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyDeleteKeyBetweenTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyDeleteKeyBetweenTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static FrequencyRowRig OnDigit()
    {
        var rig = new FrequencyRowRig(14_195_000);
        rig.Put("Freq", 6);
        return rig;
    }

    [Fact]
    public void Two_Deletes_routed_with_nothing_between_clear_the_field()
    {
        // The positive control: the route below is one that can clear.
        FrequencyRowRig.OnSta(() =>
        {
            var rig = OnDigit();
            rig.Route(Key.Delete);
            rig.Route(Key.Delete);
            Assert.True(rig.Entry!.Cleared);
        });
    }

    [Fact]
    public void Page_Down_between_two_Deletes_breaks_the_double_press()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = OnDigit();
            rig.Route(Key.Delete);
            Assert.True(rig.Entry!.Pending);
            rig.Route(Key.PageDown);                       // the slice row's own key takes it
            rig.Route(Key.Delete);
            Assert.False(rig.Entry!.Cleared);
            Assert.True(rig.Entry!.Pending);              // a second zero, still a typed change
        });
    }

    [Fact]
    public void A_key_the_window_took_first_breaks_the_double_press()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = OnDigit();
            rig.Route(Key.Delete);
            rig.Route(Key.F5, takenEarlier: true);         // as a registry command takes it
            rig.Route(Key.Delete);
            Assert.False(rig.Entry!.Cleared);
        });
    }

    [Fact]
    public void A_modifier_pressed_alone_is_not_a_key_between()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = OnDigit();
            rig.Route(Key.Delete);
            rig.Route(Key.LeftShift, takenEarlier: true);
            rig.Route(Key.Delete);
            Assert.True(rig.Entry!.Cleared);
        });
    }
    [Fact]
    public void A_caret_move_inside_the_field_is_not_a_key_between()
    {
        // Repair round 2: moving the caret within Frequency, as a pointer
        // does, keeps the double press; only its timer was ever at issue, and
        // that is pinned with a clock in Radios.Tests' FrequencyDeleteWindowTests.
        FrequencyRowRig.OnSta(() =>
        {
            var rig = OnDigit();
            rig.Route(Key.Delete);
            rig.Put("Freq", 7);
            Assert.Equal(("Freq", 7), rig.Where);
            Assert.True(rig.Entry!.Pending);
            rig.Route(Key.Delete);
            Assert.True(rig.Entry!.Cleared);
        });
    }
}
