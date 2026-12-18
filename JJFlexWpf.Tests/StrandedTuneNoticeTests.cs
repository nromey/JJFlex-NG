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

    // ---- the spoken state follows the key (repair round 2) ----

    private const int Seconds = 25;
    private int _reminded, _tones;

    private TuneReminder Reminder(StrandedTuneNotice notice, Func<long> episodeNow, Action? tone = null)
    {
        var reminder = new TuneReminder((subject, why) => _retired.Add((subject, why)), () => _reminded++, tone ?? (() => _tones++));
        reminder.Stranded = () => episodeNow() > 0;
        reminder.FirstStrandedSentencePending = () => notice.OwnsTheFirstSentence(episodeNow());
        return reminder;
    }

    /// <summary>
    /// The reminder's deadline and the stranded key's first sentence fall
    /// together (Codex's stranded check, blocker 2): one owner. The reminder
    /// due while the notice still owns the first sentence says nothing, tone
    /// and all; the notice says it once and restarts the reminder's length.
    /// </summary>
    [Fact]
    public void A_reminder_due_before_the_first_sentence_leaves_it_to_the_notice()
    {
        var notice = Notice();
        long episode = 0;
        var reminder = Reminder(notice, () => episode);
        reminder.Tick(true, false, 0, Seconds);               // the carrier is up
        episode = 1;
        notice.Began(1);                                      // stranded, 300 ms before the reminder's deadline
        reminder.Tick(true, false, Seconds * 1000L, Seconds); // due: but the first sentence is the notice's
        Assert.Equal(0, _reminded);
        Assert.Equal(0, _tones);

        Assert.True(notice.SayIfStillStranded(true, 1, 1));   // 200 ms later: said, once
        reminder.Restart(Seconds * 1000L + 200);
        Assert.Equal(1, _said);
        reminder.Tick(true, false, Seconds * 1000L + 1000, Seconds);
        Assert.Equal(0, _reminded);                           // not again a moment later

        reminder.Tick(true, false, 2 * Seconds * 1000L + 200, Seconds);
        Assert.Equal(1, _reminded);                           // a whole length after the notice: the reminder again
    }

    /// <summary>The other order: the notice speaks just before the reminder's deadline, which the restart moves a whole length on.</summary>
    [Fact]
    public void A_notice_just_before_the_reminders_deadline_moves_the_deadline_on()
    {
        var notice = Notice();
        long episode = 0;
        var reminder = Reminder(notice, () => episode);
        reminder.Tick(true, false, 0, Seconds);
        episode = 1;
        notice.Began(1);
        Assert.True(notice.SayIfStillStranded(true, 1, 1));
        reminder.Restart(Seconds * 1000L - 400);
        reminder.Tick(true, false, Seconds * 1000L, Seconds);  // the old deadline
        Assert.Equal(0, _reminded);
        Assert.Equal(1, _said);
    }

    /// <summary>The control: with no stranded key, the reminder speaks at its deadline as it always did.</summary>
    [Fact]
    public void With_no_stranded_key_the_reminder_speaks_at_its_deadline()
    {
        var notice = Notice();
        var reminder = Reminder(notice, () => 0);
        reminder.Tick(true, false, 0, Seconds);
        reminder.Tick(true, false, Seconds * 1000L, Seconds);
        Assert.Equal(1, _reminded);
        Assert.Equal(1, _tones);
    }

    /// <summary>A reminder queued or held when the strand arrives says "a carrier, not audio" with the microphone path live: withdrawn at the edge.</summary>
    [Fact]
    public void A_reminder_held_when_the_strand_arrives_is_withdrawn()
    {
        var notice = Notice();
        var reminder = Reminder(notice, () => 0);
        reminder.Withdraw("the tune tone stopped with our key still up");
        Assert.Equal(new[] { (SpeechSubject.TuneStillOn, "the tune tone stopped with our key still up") }, _retired);
    }

    /// <summary>The strand arriving while the reminder is being queued: the reminder does not queue its now-untrue sentence after the withdrawal.</summary>
    [Fact]
    public void A_strand_arriving_as_the_reminder_speaks_stops_its_sentence()
    {
        var notice = Notice();
        TuneReminder? reminder = null;
        reminder = Reminder(notice, () => 0, tone: () => reminder!.Withdraw("the tune tone stopped with our key still up"));
        reminder.Tick(true, false, 0, Seconds);
        reminder.Tick(true, false, Seconds * 1000L, Seconds);
        Assert.Equal(0, _reminded);
        Assert.Contains((SpeechSubject.TuneStillOn, "the tune tone stopped with our key still up"), _retired);
    }

    /// <summary>The tone coming back before the first sentence is delivered: it is not said, and anything unheard is withdrawn.</summary>
    [Fact]
    public void The_tone_returning_before_delivery_says_nothing()
    {
        var notice = Notice();
        notice.Began(1);
        notice.End("the stranded tune key ended");
        Assert.Contains((SpeechSubject.TuneKeyStranded, "the stranded tune key ended"), _retired);
        Assert.False(notice.SayIfStillStranded(strandedNow: true, episodeNow: 1, episode: 1));
        Assert.Equal(0, _said);
        Assert.False(notice.OwnsTheFirstSentence(1));
    }

    /// <summary>Teardown before a pending notice: nothing said after the radio has gone; a later stranded key is said again (the control).</summary>
    [Fact]
    public void Teardown_before_a_pending_notice_says_nothing()
    {
        var notice = Notice();
        notice.Began(1);
        notice.End("the connection fell");
        Assert.Contains((SpeechSubject.TuneKeyStranded, "the connection fell"), _retired);
        Assert.False(notice.SayIfStillStranded(true, 1, 1));
        Assert.Equal(0, _said);

        notice.Began(2);
        Assert.True(notice.OwnsTheFirstSentence(2));
        Assert.True(notice.SayIfStillStranded(true, 2, 2));
        Assert.Equal(1, _said);
        Assert.False(notice.SayIfStillStranded(true, 2, 2));  // and once only
        Assert.Equal(1, _said);
    }
}
