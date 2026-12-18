using System;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// A CW message the radio's queue refuses is answered false, so the message
/// key does not say "Sending" (#1364, repair round 1: <c>SendCW</c> used to
/// return true whatever <c>q.Enqueue</c> answered). And the transmit slice's
/// mode, which the message key reads to say why the keyer would drop a
/// message, is read from the transmit slice, not the receive selection.
/// </summary>
/// <remarks>
/// Runs the real FlexBase against the listen-back fake radio, as
/// <see cref="CheckTeardownAdmissionTests"/> does. The queue's refusal is
/// produced the way a stopped radio worker produces it: its main loop is off.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CwQueueAnswerTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(CwQueueAnswerTests));
    private readonly bool _callsignCheckWas = FlexBase.CallsignCheckOn;

    public CwQueueAnswerTests() => FlexBase.CallsignCheckOn = false;

    public void Dispose()
    {
        FlexBase.CallsignCheckOn = _callsignCheckWas;
        _scope.Dispose();
    }

    [Fact]
    public void A_CW_message_or_character_the_queue_refuses_is_answered_false()
    {
        using var c = new RadioCase();
        c.F.Rig.q.MainLoop = false;          // the radio's worker has stopped taking work
        Assert.False(c.F.Rig.SendCW("TEST"));
        Assert.False(c.F.Rig.SendCW('E'));

        c.F.Rig.q.MainLoop = true;           // positive control: the same rig, queue open
        Assert.True(c.F.Rig.SendCW("TEST"));
        Assert.True(c.F.Rig.SendCW('E'));
    }

    [Fact]
    public void The_transmit_slice_mode_is_read_from_the_transmit_slice()
    {
        using var c = new RadioCase();
        // RadioCase's transmit slice is USB.
        Assert.False(c.F.Rig.TransmitSliceIsInCw);

        Field(c.Tx, "_demodMode", "CW");
        Assert.True(c.F.Rig.TransmitSliceIsInCw);

        // No transmit slice of ours: unknown, not "not CW".
        Field(c.F.Rig, "_TXVFO", -1);
        Assert.Null(c.F.Rig.TransmitSliceIsInCw);
    }
}
