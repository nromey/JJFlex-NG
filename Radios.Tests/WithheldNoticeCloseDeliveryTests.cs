#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1355, repair 1 of batch 36's words (Codex's check, FIX FIRST on item
    /// 18): Settings' withheld-test notice, queued behind other speech, must
    /// not be said after Settings closes. Its stillValid answer is asked only
    /// before a REPLAY; the first hand-over goes from the arbiter's sink into
    /// the paced delivery before that answer is ever consulted. So the window's
    /// close takes the unsent copy back through its own subject
    /// (<see cref="SpeechArbiter.Supersede"/>, the road
    /// <see cref="ScreenReaderOutput.Supersede"/> takes).
    /// </summary>
    /// <remarks>
    /// Codex's composition probe, adopted: the REAL <see cref="SpeechArbiter"/>
    /// and the REAL <see cref="PacedSpeechDelivery"/>, with
    /// <see cref="FakeCompletionChannel"/> for the reader, wired as
    /// ScreenReaderOutput's EmitCore wires them on a completion-capable reader.
    /// No reader, no sound, no window. The calls are the ones Settings makes:
    /// the bool Speak overload's <see cref="SpeechArbiter.Emit"/> (its exact
    /// call is pinned below) and, at Closed, the public Supersede. The
    /// dialog's own close and subject are pinned in JJFlexWpf.Tests'
    /// SettingsConnectionFollowTests, which can reach the window but not the
    /// arbiter.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]   // reads the Lexicon, a store under the settings root
    public sealed class WithheldNoticeCloseDeliveryTests
    {
        private static string Notice => Lexicon.Get("settings.network.test_result_not_shown");
        private const string Origin = "withheld notice test";
        private const string ClosedBy = "Settings closing before it was said";

        private sealed class Rig : IDisposable
        {
            public readonly FakeSpeechClock Clock = new();
            public readonly FakeCompletionChannel Channel = new();
            public readonly PacedSpeechDelivery Pump;
            public readonly SpeechArbiter Arbiter;
            public readonly ConcurrentDictionary<long, SpeechOutcome> Outcomes = new();

            public Rig()
            {
                SpeechArbiter? a = null;
                Pump = new PacedSpeechDelivery((_, _) => SpeechDelivery.Accepted,
                    (ticket, text, outcome) => { a!.OnOutcome(ticket, text, outcome); Outcomes[ticket] = outcome; },
                    _ => 30000);
                Arbiter = a = new SpeechArbiter(Clock, () => VerbosityLevel.Chatty,
                    (text, interrupt, intent, level, origin, salvaged) => SpeechHandoff.TrackedAs(
                        interrupt ? Pump.Interrupt(Channel, text) : Pump.Enqueue(Channel, text)),
                    () => Pump.Discard("silence"), (_, _, _, _) => { }, new SpeechRateModel(), () => null,
                    (ticket, reason) => Pump.WithdrawIfQueued(ticket, reason));
            }

            /// <summary>A network test's own result, as Settings says it: the bool overload, interrupting, no subject.</summary>
            public void Result(string text) =>
                Arbiter.Emit(text, true, null, VerbosityLevel.Terse, Origin, null, additive: false, stillValid: null);

            /// <summary>The withheld notice, exactly as SayNetworkTestResultNotShown hands it to the bool overload.</summary>
            public void SayNotice(string subject, Func<bool> windowClosed) =>
                Arbiter.Emit(Notice, false, null, VerbosityLevel.Terse, Origin, subject, additive: false,
                    stillValid: () => !windowClosed());

            public void Queue(string text) =>
                Arbiter.Emit(text, false, null, VerbosityLevel.Terse, Origin, null, additive: false, stillValid: null);

            public void Complete(FakeCompletionChannel.Call call)
            {
                Channel.Complete(call);
                Assert.True(SpinWait.SpinUntil(() => Outcomes.ContainsKey(call.Ticket), 5000));
            }

            /// <summary>No new call reaches the reader within a few hundred milliseconds.</summary>
            public bool NothingMoreSaid(int seen) => !SpinWait.SpinUntil(() => Channel.Seen.Count > seen, 300);

            public void Dispose()
            {
                Arbiter.DiscardAll();
                Pump.Dispose();
                Channel.ReleaseAll();
            }
        }

        /// <summary>
        /// The repair: a newer test's result is being said; the older test's
        /// withheld notice waits behind it, unsent; Settings closes. The notice
        /// is taken back, nothing is cut, the newer result is said to its end,
        /// and what was queued after the notice is said next.
        /// </summary>
        [Fact]
        public void Closing_takes_back_a_notice_waiting_for_its_first_hand_over_and_the_newer_result_finishes()
        {
            using var r = new Rig();
            bool closed = false;
            string subject = SpeechSubject.NetworkTestResultNotShownIn("1");

            r.Result("newer result being said");
            var newer = r.Channel.WaitForCall();
            int cancels = r.Channel.CancelCalls;

            r.SayNotice(subject, () => closed);
            Assert.Equal(cancels, r.Channel.CancelCalls);        // queued: it cut nothing
            Assert.Equal(1, r.Pump.QueuedCount);                  // waiting for its first hand-over

            // Settings' Closed: the flag, then its own subject.
            closed = true;
            r.Arbiter.Supersede(subject, ClosedBy, Origin);
            Assert.Equal(0, r.Pump.QueuedCount);

            r.Queue("said after Settings closed");
            r.Complete(newer);
            Assert.False(newer.CancelledByUs);
            var next = r.Channel.WaitForCall();
            Assert.Equal("said after Settings closed", next.Text);
            r.Complete(next);

            Assert.True(r.NothingMoreSaid(2));
            Assert.DoesNotContain(r.Channel.Seen, s => s.Text == Notice);
            Assert.Equal(cancels, r.Channel.CancelCalls);
        }

        /// <summary>
        /// The control that makes the repair's silence mean something: the
        /// closed flag alone, which is all the window did before, does not stop
        /// a first hand-over (stillValid is asked before a replay, never before
        /// the first hand-over). The notice is the reader's next call, after
        /// the window has gone. Codex's measurement.
        /// </summary>
        [Fact]
        public void Control_the_closed_flag_alone_lets_the_waiting_notice_be_said_after_the_close()
        {
            using var r = new Rig();
            bool closed = false;
            string subject = SpeechSubject.NetworkTestResultNotShownIn("1");

            r.Result("newer result being said");
            var newer = r.Channel.WaitForCall();
            r.SayNotice(subject, () => closed);

            closed = true;                                         // no Supersede
            r.Queue("said after Settings closed");
            r.Complete(newer);
            var next = r.Channel.WaitForCall();
            Assert.Equal(Notice, next.Text);
            r.Complete(next);
        }

        /// <summary>
        /// Scoped to the window: closing one Settings takes back its notice and
        /// leaves another window's notice, waiting behind the same result, to
        /// be said.
        /// </summary>
        [Fact]
        public void Closing_one_window_leaves_another_window_s_notice_alone()
        {
            using var r = new Rig();
            bool firstClosed = false;
            string first = SpeechSubject.NetworkTestResultNotShownIn("1");
            string second = SpeechSubject.NetworkTestResultNotShownIn("2");
            Assert.NotEqual(first, second);

            r.Result("newer result being said");
            var newer = r.Channel.WaitForCall();
            r.SayNotice(first, () => firstClosed);
            r.SayNotice(second, () => false);
            r.Queue("marker after both");
            Assert.Equal(3, r.Pump.QueuedCount);

            firstClosed = true;
            r.Arbiter.Supersede(first, ClosedBy, Origin);
            Assert.Equal(2, r.Pump.QueuedCount);

            r.Complete(newer);
            var next = r.Channel.WaitForCall();
            Assert.Equal(Notice, next.Text);                       // the second window's
            r.Complete(next);
            var marker = r.Channel.WaitForCall();
            Assert.Equal("marker after both", marker.Text);
            r.Complete(marker);
            Assert.True(r.NothingMoreSaid(3));
            Assert.Equal(1, r.Channel.Seen.Count(s => s.Text == Notice));
        }

        /// <summary>
        /// The other boundary: a notice the reader was handed before the close
        /// is said to its end. The close cuts nothing (that would cut the
        /// reader, and whatever waits behind it). If something else then cuts
        /// it, it is not said again: the subject is superseded and stillValid
        /// says no.
        /// </summary>
        [Fact]
        public void A_notice_already_handed_to_the_reader_is_not_cut_by_the_close_and_not_replayed_after_it()
        {
            using var r = new Rig();
            bool closed = false;
            string subject = SpeechSubject.NetworkTestResultNotShownIn("1");

            // Said to its end.
            r.SayNotice(subject, () => closed);
            var said = r.Channel.WaitForCall();
            Assert.Equal(Notice, said.Text);
            int cancels = r.Channel.CancelCalls;
            closed = true;
            r.Arbiter.Supersede(subject, ClosedBy, Origin);
            Assert.Equal(cancels, r.Channel.CancelCalls);
            r.Complete(said);
            Assert.False(said.CancelledByUs);
            Assert.True(r.NothingMoreSaid(1));

            // Cut by later speech after the close: not salvaged.
            using var r2 = new Rig();
            bool closed2 = false;
            r2.SayNotice(subject, () => closed2);
            var cut = r2.Channel.WaitForCall();
            closed2 = true;
            r2.Arbiter.Supersede(subject, ClosedBy, Origin);
            r2.Result("focus returns to the main window");
            var after = r2.Channel.WaitForCall();
            Assert.True(cut.CancelledByUs);
            Assert.Equal("focus returns to the main window", after.Text);
            r2.Complete(after);
            Assert.True(r2.NothingMoreSaid(2));
            Assert.Equal(1, r2.Channel.Seen.Count(s => s.Text == Notice));
        }

        /// <summary>
        /// What this class composes is what production runs: the bool Speak
        /// overload hands its interrupt, subject and stillValid to the arbiter's
        /// Emit, and the public Supersede reaches the arbiter's.
        /// </summary>
        [Fact]
        public void The_composition_matches_the_production_speech_road()
        {
            string src = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "ScreenReaderOutput.cs"))
                .Replace("\r\n", "\n");
            int boolSpeak = src.IndexOf("public static void Speak(string message, VerbosityLevel level, bool interrupt = false, string? subject = null,",
                StringComparison.Ordinal);
            Assert.True(boolSpeak > 0);
            string body = src.Substring(boolSpeak, src.IndexOf("\n        }\n", boolSpeak, StringComparison.Ordinal) - boolSpeak);
            Assert.Contains("_arbiter.Emit(message, interrupt, null, level, origin, subject, additive: false, stillValid: stillValid);", body);
            int supersede = src.IndexOf("public static void Supersede(string subject, string by,", StringComparison.Ordinal);
            Assert.True(supersede > 0);
            Assert.Contains("_arbiter.Supersede(subject, by,",
                src.Substring(supersede, src.IndexOf("\n        }\n", supersede, StringComparison.Ordinal) - supersede));
            // EmitCore hands a completion-capable reader's text to the paced delivery, as the rig does.
            Assert.Contains("pump.Interrupt(channel, message)", src);
            Assert.Contains("pump.Enqueue(channel, message)", src);
        }
    }
}
