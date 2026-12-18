using System;
using System.Collections.Generic;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1452: the radio dropped its tune tone and kept our transmitter keyed. The
/// operator is told once, a moment after, and only if that same stranded key
/// still holds; the tune reminder says the same while it lasts, never "a
/// carrier, not audio".
/// </summary>
/// <remarks>
/// <b>Windowless.</b> An MTA thread (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>)
/// and the notice's own seams in place of the speech arbiter; no window, no
/// dispatcher, no radio.
/// </remarks>
public sealed class StrandedTuneNoticeTests
{
    private readonly List<(string Subject, string Why)> _retired = new();
    private int _said;

    public StrandedTuneNoticeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
    }

    private StrandedTuneNotice Notice() => new((subject, why) => _retired.Add((subject, why)), () => _said++);

    [Fact]
    public void A_stranded_key_still_holding_is_said_once()
    {
        var notice = Notice();
        Assert.True(notice.SayIfStillStranded(strandedNow: true, episodeNow: 3, episode: 3));
        Assert.Equal(1, _said);
    }

    [Fact]
    public void One_already_over_is_not_said()
    {
        var notice = Notice();
        Assert.False(notice.SayIfStillStranded(strandedNow: false, episodeNow: 3, episode: 3));
        Assert.Equal(0, _said);
    }

    [Fact]
    public void A_later_stranded_key_does_not_say_an_earlier_ones_sentence()
    {
        var notice = Notice();
        Assert.False(notice.SayIfStillStranded(strandedNow: true, episodeNow: 4, episode: 3));
        Assert.Equal(0, _said);
    }

    [Fact]
    public void The_key_letting_go_retires_an_unheard_sentence_by_its_own_subject()
    {
        Notice().End("the radio dropping tune");
        Assert.Equal(new[] { (SpeechSubject.TuneKeyStranded, "the radio dropping tune") }, _retired);
    }

    [Fact]
    public void It_waits_long_enough_for_an_ordinary_unkey_and_not_long()
    {
        // Our own unkey moved the interlock 117 to 136 ms after the flag
        // (measured); the bench's stranded keys lasted 4 to 56 seconds.
        Assert.InRange(StrandedTuneNotice.SayAfterMs, 300, 1000);
    }

    [Fact]
    public void The_reminder_says_the_stranded_sentence_while_one_holds()
    {
        string stranded = Lexicon.Get("audio.tune.key_stranded");
        string carrier = Lexicon.Get("audio.tune.still_on");
        Assert.False(string.IsNullOrWhiteSpace(stranded));
        Assert.NotEqual(carrier, stranded);
        Assert.Equal(stranded, TuneReminder.Sentence(stranded: true));
        Assert.Equal(carrier, TuneReminder.Sentence(stranded: false));
    }
}
