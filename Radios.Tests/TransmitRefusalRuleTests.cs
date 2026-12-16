using System;
using System.IO;
using Flex.Smoothlake.FlexLib;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1419: when the radio refuses to transmit, the operator is told why,
    /// once. The watch that answers our own key, the one decider of whether
    /// the radio's own warning is spoken, and the places they are wired.
    /// </summary>
    public sealed class TransmitRefusalRuleTests
    {
        private static TuneReading Reading(bool transmitting = false, bool notReady = false, bool? txAllowed = null,
                                           bool anotherClient = false, InterlockReason reason = InterlockReason.None) =>
            new(transmitting, transmitting, txAllowed, notReady, reason, PTTSource.SW, anotherClient);

        private static TuneReading Refusing => Reading(notReady: true, reason: InterlockReason.OUT_OF_BAND);
        private static TuneReading Ready => Reading(txAllowed: true);

        private sealed class Clock { public long Now; }

        private static (TransmitRefusalWatch watch, Clock clock) Watch(Func<TuneReading> read, Func<bool>? owed = null)
        {
            var clock = new Clock();
            return (new TransmitRefusalWatch(read, owed ?? (() => true), () => clock.Now), clock);
        }

        // ------------------------------------------------------------------
        // The watch
        // ------------------------------------------------------------------

        [Fact]
        public void A_refusal_is_reported_only_once_the_window_has_passed()
        {
            var (watch, clock) = Watch(() => Refusing);
            clock.Now = TuneAnswer.WaitMs - 1;
            Assert.Equal(RefusalWatchStep.Wait, watch.Step());   // NotReady at the press proves nothing yet
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Refused, watch.Step());
            Assert.Equal(InterlockReason.OUT_OF_BAND, watch.Last.Reason);
        }

        [Fact]
        public void A_permission_the_radio_withdrew_is_a_refusal_too()
        {
            var (watch, clock) = Watch(() => Reading(txAllowed: false));
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Refused, watch.Step());
        }

        [Fact]
        public void A_key_the_radio_takes_is_keyed_at_once()
        {
            var (watch, _) = Watch(() => Reading(transmitting: true));
            Assert.Equal(RefusalWatchStep.Keyed, watch.Step());
        }

        [Fact]
        public void Another_stations_carrier_is_not_a_refusal_of_ours()
        {
            var (watch, clock) = Watch(() => Reading(transmitting: true, anotherClient: true));
            Assert.Equal(RefusalWatchStep.Wait, watch.Step());   // not our key either
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Unanswered, watch.Step());
        }

        [Fact]
        public void A_radio_that_has_said_nothing_is_not_a_refusal()
        {
            var (watch, clock) = Watch(() => Reading());   // TXAllowed unread, interlock not NotReady
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Unanswered, watch.Step());
        }

        [Fact]
        public void A_key_that_is_over_is_abandoned_without_reading()
        {
            bool read = false;
            var (watch, clock) = Watch(() => { read = true; return Refusing; }, owed: () => false);
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Abandon, watch.Step());
            Assert.False(read);
        }

        // ------------------------------------------------------------------
        // The notice: said once
        // ------------------------------------------------------------------

        [Fact]
        public void With_no_watch_open_the_radios_warning_is_said_once_while_the_refusal_stands()
        {
            var notice = new TransmitRefusalNotice();
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, 1000, out _));
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 5000, out string why));   // the radio repeats it
            Assert.Contains("already", why);
            notice.InterlockReported(Ready);                                                    // the refusal ended
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, 9000, out _));                // a new one is said
        }

        [Fact]
        public void While_our_watch_is_open_the_radios_warning_waits_for_it()
        {
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 1010, out string why));   // the 8600 sends it within milliseconds
            Assert.Contains("watch", why);
            notice.WatchClosed(saidRefusal: true);
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 5000, out _));            // the watch said it
        }

        [Fact]
        public void A_watch_that_heard_no_refusal_leaves_the_warning_free_to_speak()
        {
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            notice.WatchClosed(saidRefusal: false);
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, 3000, out _));
        }

        [Fact]
        public void A_watch_left_open_by_a_host_that_stopped_ticking_expires()
        {
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            long past = 1000 + TuneAnswer.WaitMs + TransmitRefusalNotice.WatchGraceMs;
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, past - 1, out _));
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, past, out _));
        }

        [Fact]
        public void Every_key_of_ours_gets_its_own_answer()
        {
            var notice = new TransmitRefusalNotice();
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, 1000, out _));
            notice.WatchOpened(2000);                    // the operator keys again on the refused frequency
            notice.WatchClosed(saidRefusal: false);
            Assert.True(notice.RadioWarningShouldSpeak(Refusing, 4000, out _));
        }

        [Fact]
        public void A_warning_with_no_refusal_reading_is_not_said()
        {
            var notice = new TransmitRefusalNotice();
            Assert.False(notice.RadioWarningShouldSpeak(Ready, 1000, out _));
            Assert.False(notice.RadioWarningShouldSpeak(Reading(transmitting: true), 1000, out _));
        }

        // ------------------------------------------------------------------
        // Where it is wired
        // ------------------------------------------------------------------

        private static string Read(string relative)
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "JJFlexRadio.sln"))) dir = Path.GetDirectoryName(dir);
            Assert.True(dir != null, "repository root not found above " + AppContext.BaseDirectory);
            string path = Path.Combine(dir!, relative);
            Assert.True(File.Exists(path), "source not found: " + path);
            return File.ReadAllText(path);
        }

        [Fact]
        public void The_Fix_tools_key_is_confirmed_by_the_radios_interlock_not_our_own_Mox()
        {
            string src = Read("Radios/ChainChecks/FixerTransmitAudioBoundary.cs");
            string wait = SourceMember.CSharp(src, "private bool WaitForMox(FlexBase rig, bool wantKeyed)");
            Assert.Contains("wantKeyed ? rig.RadioConfirmsOurKey : !rig.Transmit", wait);
            string rig = Read("Radios/FlexBase.TransmitRefusal.cs");
            Assert.Contains("public bool RadioConfirmsOurKey => Transmit && RadioInterlockReportsTransmit;", rig);
        }

        [Fact]
        public void The_radios_own_warning_reaches_the_decider()
        {
            string src = Read("Radios/FlexBase.cs");
            string handler = SourceMember.CSharp(src, "private void messageReceivedHandler(MessageSeverity severity, string message)");
            Assert.Contains("\"message severity:\"", handler);   // control: the body was read
            Assert.Contains("NoteRadioMessage(severity, message);", handler);
        }

        [Fact]
        public void The_automatic_tuners_start_is_watched_for_a_refusal()
        {
            string main = Read("JJFlexWpf/MainWindow.xaml.cs");
            string press = SourceMember.CSharp(main, "private void TunePressFor(bool ours)");
            int latch = press.IndexOf("RigControl.FlexTunerOn = true;", StringComparison.Ordinal);
            int watch = press.IndexOf("WatchAtuStartForRefusal();", StringComparison.Ordinal);
            Assert.True(latch > 0, "the tuner's start is not where this test reads it");
            Assert.True(watch > latch, "the automatic tuner's start is not watched for the radio's refusal");
            string body = SourceMember.CSharp(main, "private void WatchAtuStartForRefusal()");
            Assert.Contains("new Radios.TransmitRefusalWatch(", body);
            Assert.Contains("Radios.TuneAnswer.NotKeyedSentence(answer.Last)", body);
            Assert.Contains("rig.FlexTunerOn = false;", body);   // the key for the tuner is not left asked for
        }
    }
}
