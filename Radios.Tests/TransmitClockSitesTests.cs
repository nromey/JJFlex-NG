using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Every stamp a transmit limit outside the push-to-talk controller is given
    /// comes from its own sleep-counting clock (#1271, repair round 2). A limit
    /// fed from two clocks is worse than one fed from the wrong clock: on .NET
    /// 11 <c>Environment.TickCount64</c> leaves out time asleep and
    /// <see cref="SleepInclusiveClock"/> does not, so after any sleep since
    /// Windows started the two disagree by the whole of it, and a start on one
    /// subtracted from a now on the other reads as minutes or as nothing.
    /// </summary>
    /// <remarks>
    /// These files are in JJFlexWpf, which this project does not reference, so
    /// the call sites are pinned here in source; the behaviour, a sleep across
    /// each limit ended at the first tick after waking, is
    /// <c>JJFlexWpf.Tests</c>' <c>SleepAcrossSendAndHoldLimitsTests</c>.
    /// Comments are stripped first, so a pin can be neither satisfied nor
    /// broken by one.
    /// </remarks>
    public sealed class TransmitClockSitesTests
    {
        private static string Read(params string[] parts)
        {
            string path = Path.Combine(IntegrationPassTree.Root, Path.Combine(parts));
            Assert.True(File.Exists(path), path + " has moved; this rule is scanning nothing.");
            return Regex.Replace(File.ReadAllText(path), @"//[^\n]*", "");
        }

        /// <summary>Every call to <paramref name="call"/>, its argument list included up to the line's end.</summary>
        private static string[] Calls(string src, string call) =>
            src.Split('\n').Where(l => l.Contains(call, StringComparison.Ordinal)).Select(l => l.Trim()).ToArray();

        [Fact]
        public void A_recording_send_is_started_and_ticked_on_the_senders_own_clock()
        {
            string src = Read("JJFlexWpf", "VoiceMessageSender.cs");
            string[] starts = Calls(src, "VoiceMessageSend.Begin(").Concat(Calls(src, "VoiceMessageSend.BeginKeyed(")).ToArray();
            string[] ticks = Calls(src, "send.Tick(");
            Assert.Equal(2, starts.Length);   // positive control: the plain send and the box send
            Assert.Single(ticks);
            foreach (string line in starts.Concat(ticks))
                Assert.True(line.Contains("ClockMs()", StringComparison.Ordinal), "not on the sender's clock: " + line);
            Assert.Contains("internal static Func<long> ClockMs { get; set; } = SleepInclusiveClock.NowMs;", src);
        }

        [Fact]
        public void The_system_wide_watch_is_given_every_stamp_from_its_own_clock_and_nothing_else_is()
        {
            string src = Read("JJFlexWpf", "SystemWideKeys.cs");
            string[] watch = new[] { "_watch.NoteDown(", "_watch.NoteUp(", "_watch.HandOffHold(", "_watch.Poll(" }
                .SelectMany(c => Calls(src, c)).ToArray();
            Assert.Equal(5, watch.Length);   // positive control: the hook's down and up, two hand-offs, the poll
            foreach (string line in watch)
                Assert.True(line.Contains("(WatchClockMs()", StringComparison.Ordinal), "the watch fed another clock: " + line);
            Assert.Contains("internal static Func<long> WatchClockMs { get; set; } = SleepInclusiveClock.NowMs;", src);

            // The layer and the bare Control gestures stay on Environment.TickCount64,
            // because a bare Control's time is compared with the check's countdown,
            // which stamps that clock. Both sides move together or neither does.
            string[] others = new[] { "_layer.Touch(", "_layer.Poll(", "_bareGestures.Observe(" }
                .SelectMany(c => Calls(src, c)).ToArray();
            Assert.Equal(4, others.Length);   // positive control
            foreach (string line in others)
                Assert.DoesNotContain("WatchClockMs", line);
            string countdown = Read("JJFlexWpf", "Dialogs", "CheckYourAudioDialog.Countdown.cs");
            Assert.Contains("_countdownStartedTick = Environment.TickCount64;", countdown);
            Assert.Contains("Activated += (s, e) => _activeSinceTick = Environment.TickCount64;", countdown);
        }

        [Fact]
        public void The_tune_reminder_is_given_every_stamp_from_its_own_clock()
        {
            string src = Read("JJFlexWpf", "MainWindow.xaml.cs");
            string[] stamps = Calls(src, "_tuneReminder.Tick(").Concat(Calls(src, "_tuneReminder.Restart(")).ToArray();
            Assert.Equal(3, stamps.Length);   // positive control: the tick and two restarts
            foreach (string line in stamps)
                Assert.True(line.Contains("TuneReminderClock()", StringComparison.Ordinal), "the reminder fed another clock: " + line);
            Assert.Contains("internal static Func<long> TuneReminderClock { get; set; } = Radios.SleepInclusiveClock.NowMs;", src);
        }

        [Fact]
        public void A_check_times_its_key_on_its_own_clock_and_never_on_the_wall_clock()
        {
            string src = Read("JJFlexWpf", "Dialogs", "CheckYourAudioDialog.Check.cs");
            Assert.Single(Calls(src, "_keyedAtMs = KeyedClockMs();"));
            Assert.Contains("var elapsed = KeyedSeconds;", src);
            Assert.Contains("internal static Func<long> KeyedClockMs { get; set; } = SleepInclusiveClock.NowMs;", src);
            Assert.DoesNotContain("_keyedAt =", src);
            Assert.DoesNotContain("DateTime.UtcNow - _keyedAt", src);
        }
    }
}
