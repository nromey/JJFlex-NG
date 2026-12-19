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

    // ---- J1: the rig unkeys a stranded key by itself (repair round 6) ----

    [Fact]
    public void A_key_being_unkeyed_by_itself_has_its_outcome_said_in_place_of_the_warning()
    {
        var notice = Notice();
        var outcomes = new List<bool>();
        notice.Began(3);
        notice.UnkeyStarted(3);
        Assert.True(notice.OwnsTheFirstSentence(3), "the reminder leaves it to the outcome");
        Assert.False(notice.SayIfStillStranded(strandedNow: true, episodeNow: 3, episode: 3));
        Assert.Equal(0, _said);                               // the warning is not said
        Assert.True(notice.OwnsTheFirstSentence(3), "still the outcome's");

        Assert.True(notice.Unkeyed(3, took: true, outcomes.Add));
        Assert.Equal(new[] { true }, outcomes);
        Assert.False(notice.OwnsTheFirstSentence(3), "settled");
        Assert.False(notice.Unkeyed(3, took: false, outcomes.Add));   // once
        Assert.True(notice.End(3, "the stranded tune key ended"));
        Assert.Equal(new[] { true }, outcomes);
        Assert.Equal(0, _said);
    }

    [Fact]
    public void An_unkey_that_did_not_take_is_said_and_hands_the_key_to_the_reminder()
    {
        var notice = Notice();
        var outcomes = new List<bool>();
        notice.Began(5);
        notice.UnkeyStarted(5);
        Assert.True(notice.Unkeyed(5, took: false, outcomes.Add));
        Assert.Equal(new[] { false }, outcomes);
        Assert.False(notice.OwnsTheFirstSentence(5), "the reminder carries on with the stranded sentence");
        Assert.False(notice.SayIfStillStranded(strandedNow: true, episodeNow: 5, episode: 5));
        Assert.Equal(0, _said);
    }

    [Fact]
    public void An_older_keys_unkey_outcome_says_nothing_over_a_newer_key()
    {
        var notice = Notice();
        var outcomes = new List<bool>();
        notice.Began(3);
        notice.UnkeyStarted(3);
        notice.Began(4);
        notice.UnkeyStarted(3);                               // late: not this notice's any more
        Assert.False(notice.Unkeyed(3, took: true, outcomes.Add));
        Assert.Empty(outcomes);
        Assert.True(notice.SayIfStillStranded(strandedNow: true, episodeNow: 4, episode: 4));   // the newer key's warning, as before
        Assert.Equal(1, _said);
    }

    [Fact]
    public void The_outcome_sentences_are_in_the_lexicon_under_their_own_subjects()
    {
        Assert.False(string.IsNullOrWhiteSpace(Lexicon.Get("audio.tune.key_stranded_unkeyed")));
        Assert.False(string.IsNullOrWhiteSpace(Lexicon.Get("audio.tune.key_stranded_unkey_failed")));
        Assert.NotEqual(SpeechSubject.TuneKeyStranded, SpeechSubject.TuneKeyStrandedUnkeyed);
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

/// <summary>
/// #1452 repair round 3 (Codex's stranded recheck B2): the main window keeps
/// one <see cref="StrandedTuneNotice"/> for the life of the app, while a
/// reconnect makes a new <see cref="FlexBase"/>. A stranded key on the new rig
/// still gets its first warning, and a begin from the replaced rig, run after
/// the replacement, is not acted on.
/// </summary>
/// <remarks>
/// Windowless: an MTA thread, unconnected rigs whose radio objects are built
/// bare, and the notice's own seams in place of the speech arbiter. The
/// order is the app's: a strand on the first rig, said; it ends; the
/// connection is torn down (the window's teardown ends the notice); a new rig
/// is made and assigned; it strands.
/// </remarks>
[Collection("TuneDoors")]
public sealed class ReplacedRigStrandedTuneNoticeTests : IDisposable
{
    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
    private readonly List<FlexBase> _rigs = new();
    private readonly List<(string Subject, string Why)> _retired = new();
    private int _said;

    public ReplacedRigStrandedTuneNoticeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
    }

    public void Dispose()
    {
        foreach (var rig in _rigs)
        {
            typeof(FlexBase).GetField("theRadio", Any)!.SetValue(rig, null);
            try { rig.Dispose(); } catch { }
        }
    }

    private StrandedTuneNotice Notice() => new((subject, why) => _retired.Add((subject, why)), () => _said++);

    /// <summary>A new rig, as NewRigControl makes one, with a bare radio object.</summary>
    private FlexBase NewRig()
    {
        var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        var field = typeof(FlexBase).GetField("theRadio", Any)!;
        field.SetValue(rig, Activator.CreateInstance(field.FieldType, Any, null, new object[] { false }, null));
        _rigs.Add(rig);
        return rig;
    }

    /// <summary>The rig recognises a stranded key, as its read loop does.</summary>
    private static long Strand(FlexBase rig)
    {
        object radio = typeof(FlexBase).GetField("theRadio", Any)!.GetValue(rig)!;
        typeof(FlexBase).GetMethod("StrandTuneKey", Any)!.Invoke(rig, new object?[] { radio, 1L, 1L, "a test strand", null, false });
        Assert.True(rig.TuneKeyStranded, "control: stranded");
        return rig.TuneKeyStrandedEpisode;
    }

    private static void EndStrand(FlexBase rig) =>
        typeof(FlexBase).GetMethod("EndStrandedTuneKey", Any)!.Invoke(rig, new object[] { "StrandedKeyEnded", "the interlock let go" });

    /// <summary>What the window does for a begin, on the read loop and then on its own thread, with the rig it holds now.</summary>
    private static bool BeginAndSay(StrandedTuneNotice notice, FlexBase rigNow, long episode)
    {
        if (!StrandedTuneNotice.FromTheRigNow(rigNow, episode)) return false;
        notice.Began(episode);
        return notice.SayIfStillStranded(rigNow.TuneKeyStranded, rigNow.TuneKeyStrandedEpisode, episode);
    }

    [Fact]
    public void A_new_rigs_first_stranded_key_is_said_after_a_reconnect()
    {
        var notice = Notice();
        FlexBase first = NewRig();
        long a = Strand(first);
        Assert.True(BeginAndSay(notice, first, a));           // the first rig's warning
        EndStrand(first);
        notice.End("the stranded tune key ended");            // its end handler
        notice.End("the radio's events were unwired");        // CloseTheRadio's teardown

        FlexBase second = NewRig();                           // NewRigControl, assigned to the same window
        Assert.Equal(0, second.TuneKeyStrandedEpisode);       // control: nothing stranded on it yet
        long b = Strand(second);
        Assert.NotEqual(a, b);
        Assert.True(BeginAndSay(notice, second, b));          // and the new rig's, too
        Assert.Equal(2, _said);
    }

    [Fact]
    public void A_begin_from_the_replaced_rig_run_after_the_replacement_is_not_acted_on()
    {
        var notice = Notice();
        FlexBase first = NewRig();
        long a = Strand(first);                               // recognised; its post is still queued
        notice.End("the radio's events were unwired");        // teardown before the post ran
        FlexBase second = NewRig();

        Assert.False(StrandedTuneNotice.FromTheRigNow(second, a));   // the late post, run against the new rig
        Assert.False(BeginAndSay(notice, second, a));
        Assert.Equal(0, _said);

        long b = Strand(second);                              // the new rig's own stranded key
        Assert.True(StrandedTuneNotice.FromTheRigNow(second, b));
        Assert.True(BeginAndSay(notice, second, b));
        Assert.Equal(1, _said);
        Assert.False(StrandedTuneNotice.FromTheRigNow(second, a));   // and a late one after that is still not acted on
    }

    [Fact]
    public void A_superseded_episode_on_the_same_rig_is_not_the_rigs_now()
    {
        FlexBase rig = NewRig();
        long a = Strand(rig);
        EndStrand(rig);
        long b = Strand(rig);
        Assert.True(b > a);
        Assert.False(StrandedTuneNotice.FromTheRigNow(rig, a));
        Assert.True(StrandedTuneNotice.FromTheRigNow(rig, b));
        Assert.False(StrandedTuneNotice.FromTheRigNow(null, b));
    }
}

/// <summary>
/// #1452 repair round 3 (Codex's stranded recheck, noted): ending a tune's
/// answer does not end a stranded key's sentence. The answer ends when the
/// tune keys, when a new tune is pressed and at our own tune off; a strand
/// recognised before the answer's first tick was settled there unsaid, while
/// the answer could still say "Tune on" with the tone gone. Only the strand's
/// own end, the tone rising, or teardown settle it.
/// </summary>
/// <remarks>
/// Windowless: an MTA thread and the main window built as an uninitialized
/// object, with the notice and the reminder on their own seams.
/// </remarks>
[Collection("TuneDoors")]
public sealed class AnswerEndStrandedTuneNoticeTests
{
    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
    private readonly List<(string Subject, string Why)> _retired = new();
    private int _said;
    private readonly StrandedTuneNotice _notice;
    private readonly MainWindow _window;

    public AnswerEndStrandedTuneNoticeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
        _notice = new StrandedTuneNotice((subject, why) => _retired.Add((subject, why)), () => _said++);
        _window = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_strandedTuneNotice", Any)!.SetValue(_window, _notice);
        typeof(MainWindow).GetField("_tuneReminder", Any)!.SetValue(_window, new TuneReminder((_, _) => { }, () => { }, () => { }));
    }

    private void Call(string method, string why) =>
        typeof(MainWindow).GetMethod(method, Any)!.Invoke(_window, new object[] { why });

    [Theory]
    [InlineData("the tune keyed")]
    [InlineData("a new tune was pressed")]
    [InlineData("tune off")]
    public void A_strand_recognised_before_the_answers_first_tick_is_still_said(string why)
    {
        _notice.Began(41);                                    // recognised on the read loop
        Call("EndTuneAnswer", why);                           // the answer ends
        Assert.True(_notice.OwnsTheFirstSentence(41));
        Assert.DoesNotContain(_retired, r => r.Subject == SpeechSubject.TuneKeyStranded);
        Assert.True(_notice.SayIfStillStranded(strandedNow: true, episodeNow: 41, episode: 41));
        Assert.Equal(1, _said);
    }

    /// <summary>The control: teardown still settles it and retires an unheard one.</summary>
    [Fact]
    public void Teardown_still_settles_it()
    {
        _notice.Began(42);
        Call("EndTuneAnswer", "the connection fell");
        Call("StopStrandedTuneNotice", "the connection fell");
        Assert.Contains((SpeechSubject.TuneKeyStranded, "the connection fell"), _retired);
        Assert.False(_notice.SayIfStillStranded(true, 42, 42));
        Assert.Equal(0, _said);
    }
}

/// <summary>
/// #1452 repair round 4 (Codex's stranded recheck 3): an old end retires only
/// its own episode. A stranded key's end raised on another thread can arrive
/// after a newer strand has begun: from a replaced rig, or behind a newer key
/// on the same one. It used to settle the newest episode and withdraw the
/// reminder, so the newer key's first warning was never said.
/// </summary>
/// <remarks>
/// Windowless: an MTA thread and the main window built as an uninitialized
/// object, with the notice and the reminder on their own seams; the real
/// private end handler is invoked.
/// </remarks>
[Collection("TuneDoors")]
public sealed class OldEndStrandedTuneNoticeTests
{
    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
    private readonly List<(string Subject, string Why)> _retired = new();
    private readonly List<(string Subject, string Why)> _reminderRetired = new();
    private int _said;
    private readonly StrandedTuneNotice _notice;
    private readonly MainWindow _window;

    public OldEndStrandedTuneNoticeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
        _notice = new StrandedTuneNotice((subject, why) => _retired.Add((subject, why)), () => _said++);
        _window = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_strandedTuneNotice", Any)!.SetValue(_window, _notice);
        typeof(MainWindow).GetField("_tuneReminder", Any)!.SetValue(_window,
            new TuneReminder((subject, why) => _reminderRetired.Add((subject, why)), () => { }, () => { }));
    }

    private void Ended(long episode) =>
        typeof(MainWindow).GetMethod("TuneKeyStrandedEndedHandler", Any)!.Invoke(_window, new object[] { episode });

    private void Teardown() =>
        typeof(MainWindow).GetMethod("StopStrandedTuneNotice", Any)!.Invoke(_window, new object[] { "the connection fell" });

    /// <summary>Codex's probe: begin 41, end at teardown, begin 42, then an old end for 41 arrives. 42's warning is still said.</summary>
    [Fact]
    public void An_old_end_leaves_a_newer_strands_warning_to_be_said()
    {
        _notice.Began(41);
        Teardown();
        _notice.Began(42);
        Assert.True(_notice.OwnsTheFirstSentence(42), "control: 42's first sentence is the notice's");
        _retired.Clear();

        Ended(41);                                            // the old end, delivered late

        Assert.True(_notice.OwnsTheFirstSentence(42));
        Assert.DoesNotContain(_retired, r => r.Subject == SpeechSubject.TuneKeyStranded);
        Assert.Empty(_reminderRetired);                       // the reminder is not withdrawn for it either
        Assert.True(_notice.SayIfStillStranded(strandedNow: true, episodeNow: 42, episode: 42));
        Assert.Equal(1, _said);
    }

    /// <summary>The control: its own end settles it and retires its sentence and the reminder's.</summary>
    [Fact]
    public void Its_own_end_still_settles_it()
    {
        _notice.Began(42);
        Ended(42);
        Assert.Contains((SpeechSubject.TuneKeyStranded, "the stranded tune key ended"), _retired);
        Assert.NotEmpty(_reminderRetired);
        Assert.False(_notice.SayIfStillStranded(true, 42, 42));
        Assert.Equal(0, _said);
    }

    /// <summary>An end that beats its own begin here settles it, so the begin that follows says nothing.</summary>
    [Fact]
    public void An_end_that_beats_its_own_begin_still_settles_it()
    {
        _notice.Began(42);
        Ended(43);
        _notice.Began(43);
        Assert.False(_notice.OwnsTheFirstSentence(43));
        Assert.False(_notice.SayIfStillStranded(true, 43, 43));
        Assert.Equal(0, _said);
    }

    // ---- the generic fall too (repair round 5, Codex's stranded recheck 4) ----

    private void Fell(long episode) =>
        typeof(MainWindow).GetMethod("TuneCarrierFellHandler", Any)!.Invoke(_window, new object[] { episode });

    /// <summary>Codex's probe: 41 began and ended, 42 began, then 41's deferred fall arrives late. 42's warning is still said, and its reminder is not ended.</summary>
    [Fact]
    public void An_old_strands_late_fall_leaves_a_newer_strands_warning_and_reminder()
    {
        _notice.Began(41);
        Ended(41);
        _notice.Began(42);
        Assert.True(_notice.OwnsTheFirstSentence(42), "control: 42's first sentence is the notice's");
        _retired.Clear();
        _reminderRetired.Clear();

        Fell(41);                                             // the old strand's fall, delivered late

        Assert.True(_notice.OwnsTheFirstSentence(42));
        Assert.DoesNotContain(_retired, r => r.Subject == SpeechSubject.TuneKeyStranded);
        Assert.Empty(_reminderRetired);                       // the reminder is not ended for it
        Assert.True(_notice.SayIfStillStranded(strandedNow: true, episodeNow: 42, episode: 42));
        Assert.Equal(1, _said);
    }

    /// <summary>The control: a strand's own fall still settles its sentence and ends the reminder.</summary>
    [Fact]
    public void A_strands_own_fall_still_settles_it_and_ends_the_reminder()
    {
        _notice.Began(42);
        Fell(42);
        Assert.Contains((SpeechSubject.TuneKeyStranded, "the radio dropping tune"), _retired);
        Assert.Contains(_reminderRetired, r => r.Subject == SpeechSubject.TuneStillOn);
        Assert.False(_notice.SayIfStillStranded(true, 42, 42));
        Assert.Equal(0, _said);
    }

    /// <summary>A fall that ends no stranded key still ends the reminder, as before, and leaves a strand's sentence to that strand's own end.</summary>
    [Fact]
    public void A_fall_that_ends_no_strand_ends_the_reminder_and_leaves_the_notice_alone()
    {
        _notice.Began(42);
        Fell(0);
        Assert.Contains(_reminderRetired, r => r.Subject == SpeechSubject.TuneStillOn);
        Assert.DoesNotContain(_retired, r => r.Subject == SpeechSubject.TuneKeyStranded);
        Assert.True(_notice.OwnsTheFirstSentence(42));
    }
}

/// <summary>
/// #1452 repair round 5 (Codex's stranded recheck 4): the Home Tune carrier
/// button shows a stranded key of ours. A late strand is recognised after the
/// early zero's bound has already unchecked the button with its ordinary fall,
/// and a refresh that only ever unchecked left it showing no tune while our
/// transmitter was still keyed, which is what a screen reader reads back.
/// </summary>
/// <remarks>
/// Windowless: an MTA test thread, a bare rig, and the button an unhosted
/// toggle on a private STA thread with no presentation source; the main window
/// is an uninitialized object and the real refresh is called.
/// </remarks>
[Collection("TuneDoors")]
public sealed class HomeButtonStrandedTuneNoticeTests : IDisposable
{
    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });

    public HomeButtonStrandedTuneNoticeTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        var field = typeof(FlexBase).GetField("theRadio", Any)!;
        field.SetValue(_rig, Activator.CreateInstance(field.FieldType, Any, null, new object[] { false }, null));
    }

    public void Dispose()
    {
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
        try { _rig.Dispose(); } catch { }
    }

    private void Strand()
    {
        object radio = typeof(FlexBase).GetField("theRadio", Any)!.GetValue(_rig)!;
        typeof(FlexBase).GetMethod("StrandTuneKey", Any)!.Invoke(_rig, new object?[] { radio, 1L, 1L, "a test strand", null, false });
        Assert.True(_rig.TuneKeyStranded, "control: stranded");
    }

    private void EndStrand() =>
        typeof(FlexBase).GetMethod("EndStrandedTuneKey", Any)!.Invoke(_rig, new object[] { "StrandedKeyEnded", "the interlock let go" });

    private void OnAnUnhostedTuneButton(bool startChecked, Action<MainWindow, System.Windows.Controls.Primitives.ToggleButton> run)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var button = new System.Windows.Controls.Primitives.ToggleButton { IsChecked = startChecked };
                Assert.Null(System.Windows.PresentationSource.FromVisual(button));
                var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("TuneToggleButton", Any)!.SetValue(main, button);
                main.RigControl = _rig;
                run(main, button);
            }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the button test did not finish");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Codex's probe: the ordinary fall's refresh unchecks the button; then our key is recognised stranded, and the refresh checks it again. Its end unchecks it.</summary>
    [Fact]
    public void A_late_strand_checks_the_button_the_fall_unchecked_and_its_end_unchecks_it()
    {
        bool? afterFall = null, whileStranded = null, afterEnd = null;
        OnAnUnhostedTuneButton(startChecked: true, (main, button) =>
        {
            main.TuneToggleFollowsTheFlag();                  // the bound's ordinary fall
            afterFall = button.IsChecked;
            Strand();                                         // the late report of our key
            Assert.Equal(true, _rig.TuneAskedOrUpWithoutWaiting);   // control: the live getter reads it up
            main.TuneToggleFollowsTheFlag();
            whileStranded = button.IsChecked;
            EndStrand();
            main.TuneToggleFollowsTheFlag();
            afterEnd = button.IsChecked;
        });
        Assert.Equal(false, afterFall);                       // control: the fall unchecked it
        Assert.Equal(true, whileStranded);                    // our transmitter is still keyed: shown checked
        Assert.Equal(false, afterEnd);
    }

    /// <summary>
    /// A fall that did not end the stranded key now up on the rig (an older
    /// strand's, or one ending none) retires nothing of it: not its warning,
    /// not its reminder (repair round 5). The control is that key's own fall.
    /// </summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_fall_that_did_not_end_the_rigs_live_strand_retires_nothing_of_it(long which)
    {
        var retired = new List<(string Subject, string Why)>();
        var reminderRetired = new List<(string Subject, string Why)>();
        var notice = new StrandedTuneNotice((subject, why) => retired.Add((subject, why)), () => { });
        var window = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_strandedTuneNotice", Any)!.SetValue(window, notice);
        typeof(MainWindow).GetField("_tuneReminder", Any)!.SetValue(window,
            new TuneReminder((subject, why) => reminderRetired.Add((subject, why)), () => { }, () => { }));
        window.RigControl = _rig;
        var fell = typeof(MainWindow).GetMethod("TuneCarrierFellHandler", Any)!;

        Strand();
        long live = _rig.TuneKeyStrandedEpisode;
        notice.Began(live);
        long episode = which == 0 ? 0 : live - 1;             // a fall that ends none, or an older strand's
        fell.Invoke(window, new object[] { episode });
        Assert.Empty(reminderRetired);
        Assert.Empty(retired);
        Assert.True(notice.OwnsTheFirstSentence(live));

        EndStrand();                                          // the control: its own end and fall
        Assert.False(_rig.TuneKeyStranded);
        fell.Invoke(window, new object[] { live });
        Assert.Contains(reminderRetired, r => r.Subject == SpeechSubject.TuneStillOn);
        Assert.Contains(retired, r => r.Subject == SpeechSubject.TuneKeyStranded);
    }

    /// <summary>
    /// Codex's note on round 5 (repair round 6): a late rise adopted as ours,
    /// or a late strand's tone back before a posted refresh ran, with the
    /// button unchecked by the fall before it. Our own tone is up, so the
    /// refresh checks it; checking starts nothing.
    /// </summary>
    [Fact]
    public void Our_own_tone_up_with_the_button_unchecked_is_checked_again()
    {
        bool? shown = null;
        object radio = typeof(FlexBase).GetField("theRadio", Any)!.GetValue(_rig)!;
        var tone = radio.GetType().GetField("_txTune", Any)!;
        try
        {
            OnAnUnhostedTuneButton(startChecked: false, (main, button) =>
            {
                tone.SetValue(radio, true);
                Assert.False(_rig.TuneKeyStranded, "control: not a strand");
                Assert.True(_rig.OurTuneToneUp, "control: our own tone up");
                Assert.Equal(true, _rig.TuneAskedOrUpWithoutWaiting);
                main.TuneToggleFollowsTheFlag();
                shown = button.IsChecked;
            });
        }
        finally { tone.SetValue(radio, false); }
        Assert.Equal(true, shown);
    }

    /// <summary>The control: with nothing of ours up, the refresh never checks the button.</summary>
    [Fact]
    public void With_nothing_of_ours_up_the_refresh_leaves_the_button_unchecked()
    {
        bool? shown = null;
        OnAnUnhostedTuneButton(startChecked: false, (main, button) =>
        {
            Assert.Equal(false, _rig.TuneAskedOrUpWithoutWaiting);
            main.TuneToggleFollowsTheFlag();
            shown = button.IsChecked;
        });
        Assert.Equal(false, shown);
    }

    /// <summary>The window's begin handler refreshes the button on its own thread, after the notice hears the begin.</summary>
    [Fact]
    public void The_begin_handler_refreshes_the_button()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "JJFlexRadio.sln"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.True(dir != null, "repository root not found");
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "JJFlexWpf", "MainWindow.xaml.cs"));
        int start = src.IndexOf("private void TuneKeyStrandedHandler(long episode)", StringComparison.Ordinal);
        int end = src.IndexOf("private void TuneKeyStrandedEndedHandler(long episode)", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string body = src.Substring(start, end - start);
        int posted = body.IndexOf("Dispatcher.BeginInvoke(new Action(() => TuneKeyStrandedHandler(episode)));", StringComparison.Ordinal);
        int began = body.IndexOf("_strandedTuneNotice.Began(episode);", posted, StringComparison.Ordinal);
        int refresh = body.IndexOf("TuneToggleFollowsTheFlag();", began, StringComparison.Ordinal);
        Assert.True(posted > 0 && began > posted && refresh > began, "the window-thread branch refreshes the button after the begin");
    }
}
