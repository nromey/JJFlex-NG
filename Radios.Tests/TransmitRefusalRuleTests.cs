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
        // Refused at the press, before any key (repair round 2; ruled by Noel
        // 2026-12-16 13:59). The states and readings are the 8600's, from the
        // 2026-12-16 08:03 bench trace.
        // ------------------------------------------------------------------

        [Fact]
        public void A_transmitting_reading_not_tied_to_this_keys_write_is_not_its_answer()
        {
            // Repair round 3 (Codex's re-check): a carrier still reported from
            // before this key's own ON confirmed a quick re-press.
            bool ours = false;
            var clock = new Clock();
            var watch = new TransmitRefusalWatch(() => Reading(transmitting: true), () => true, () => clock.Now, () => ours);
            Assert.Equal(RefusalWatchStep.Wait, watch.Step());
            ours = true;                                                        // the radio's Transmitting after our write
            Assert.Equal(RefusalWatchStep.Keyed, watch.Step());
            // Never confirmed by the window's end: unanswered, not refused.
            ours = false;
            var late = new TransmitRefusalWatch(() => Reading(transmitting: true), () => true, () => clock.Now, () => ours);
            clock.Now = TuneAnswer.WaitMs;
            Assert.Equal(RefusalWatchStep.Unanswered, late.Step());
            // Control: a host with no key of its own keeps the old rule.
            Assert.Equal(RefusalWatchStep.Keyed, Watch(() => Reading(transmitting: true)).watch.Step());
        }

        [Fact]
        public void The_doors_that_say_transmitting_say_it_on_the_radios_report()
        {
            // Repair round 3: push to talk in a dialog and Check your audio
            // said their own "Transmitting" at the press.
            string main = Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs"));
            int door = main.IndexOf("private void PttEdgeFromOutsideHome(bool down, PttDoor door)", StringComparison.Ordinal);
            string body = main.Substring(door, main.IndexOf("private bool PttHeldThroughDrop(bool down)", door, StringComparison.Ordinal) - door);
            int confirmed = body.IndexOf("_pttController.SayWhenTheRadioConfirms(", StringComparison.Ordinal);
            int now = body.IndexOf("Radios.TransmitSliceNotice.SayAfterKey(RigControl, \"push to talk in a dialog\")", StringComparison.Ordinal);
            Assert.True(confirmed > 0 && now > confirmed, "the notice waits for the radio first; said at once only with nothing to wait on");
            // The return must be found, and found between the two (#1498): a
            // missing one reads -1, which is "less than" anything.
            int handedOn = body.IndexOf("return;", confirmed, StringComparison.Ordinal);
            Assert.True(handedOn > confirmed && handedOn < now, "push to talk returns once the radio's watch has the notice");

            string check = Read(Path.Combine("JJFlexWpf", "Dialogs", "CheckYourAudioDialog.Check.cs"));
            int fn = check.IndexOf("bool SayConfirmation()", StringComparison.Ordinal);
            int word = check.IndexOf("ScreenReaderOutput.Speak(\"Transmitting\"", StringComparison.Ordinal);
            // Since Sprint 49's merge into main the check's own wait is the
            // radio's report: it awaits Sprint 49's confirmation of its key
            // (the radio's TRANSMITTING from our software key and our handle),
            // refuses and returns when that never comes, and says the line only
            // after it. Handing the line on to push to talk's watch as well
            // waited a second time for an answer already in.
            int confirm = check.IndexOf("bool keyConfirmed = keyWritten && await rig.OwnKeyConfirmedAsync(askedKey);", StringComparison.Ordinal);
            int refused = check.IndexOf("if (!keyConfirmed || startGone || !stillOurs)", confirm, StringComparison.Ordinal);
            int wait = check.IndexOf("            SayConfirmation();", StringComparison.Ordinal);
            Assert.True(confirm > 0 && refused > confirm,
                "Check your audio's key is confirmed on the radio's report, and refused without it, before its Transmitting");
            // The refusal's own return, inside its own block (#1498). This
            // searched for any return before SayConfirmation, so with the
            // guard's return removed it found the next guard's (the
            // IsTransmitting rollback) and passed; and a missing return read
            // -1, which passed too. The block ends where the confirmed path's
            // comment begins, so a return found past that is not the guard's.
            int confirmedPath = check.IndexOf("// Confirmed: the transmit slice notice is committed now.", refused, StringComparison.Ordinal);
            int refusedReturn = check.IndexOf("return false;", refused, StringComparison.Ordinal);
            Assert.True(confirmedPath > refused, "the confirmed path follows the refusal's block");
            Assert.True(refusedReturn > refused && refusedReturn < confirmedPath,
                "a key the radio never confirmed returns from the refusal's own block, before the confirmed path");
            Assert.True(confirmedPath < fn, "the refusal and the confirmed path come before SayConfirmation");
            Assert.True(fn > refused && word > fn && wait > word, "Check your audio's Transmitting is said on the radio's report");
            Assert.DoesNotContain("SayWhenTheRadioConfirms(SayConfirmation)", check);
            Assert.Equal(check.LastIndexOf("ScreenReaderOutput.Speak(\"Transmitting\"", StringComparison.Ordinal), word);
        }

        [Fact]
        public void Out_of_band_the_radio_already_refuses_before_any_key()
        {
            // NotReady, OUT_OF_BAND or PA_RANGE, TXAllowed false: held long before any press.
            Assert.True(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.NotReady,
                Reading(notReady: true, txAllowed: false, reason: InterlockReason.OUT_OF_BAND)));
            // NotReady alone, TXAllowed not yet read.
            Assert.True(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.NotReady, Refusing));
            // No transmit slice: Receive, NO_TX_ASSIGNED, TXAllowed false.
            Assert.True(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.Receive,
                Reading(txAllowed: false, reason: InterlockReason.NO_TX_ASSIGNED)));
        }

        [Theory]
        [InlineData(InterlockState.Ready)]
        [InlineData(InterlockState.PTTRequested)]
        [InlineData(InterlockState.UnkeyRequested)]
        public void A_reading_on_its_way_up_or_down_or_merely_ready_never_refuses(InterlockState state)
        {
            Assert.False(TransmitRefusalWatch.RefusesBeforeTheKey(state, Ready));
            // Even with FlexLib's TXAllowed a line behind: the trace shows Ready
            // reached while the cache still read false, for one millisecond.
            Assert.False(TransmitRefusalWatch.RefusesBeforeTheKey(state, Reading(txAllowed: false)));
        }

        [Fact]
        public void An_unread_permission_or_a_carrier_on_the_air_never_refuses_at_the_press()
        {
            Assert.False(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.Receive, Reading()));
            Assert.False(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.Transmitting,
                Reading(transmitting: true, txAllowed: false)));
            // Another station's carrier has its own door and its own sentence.
            Assert.False(TransmitRefusalWatch.RefusesBeforeTheKey(InterlockState.Transmitting,
                Reading(transmitting: true, anotherClient: true)));
        }

        [Fact]
        public void Push_to_talk_and_the_lock_refuse_from_the_radios_reading_before_the_key_and_after_the_rules()
        {
            string src = Read(Path.Combine("JJFlexWpf", "PttSafetyController.cs"));
            int down = src.IndexOf("public void PttDown()", StringComparison.Ordinal);
            int refuse = src.IndexOf("RefuseFromTheRadiosReading(\"push to talk\", held: true)", down, StringComparison.Ordinal);
            int write = src.IndexOf("SetTx(true);", down, StringComparison.Ordinal);
            int rules = src.IndexOf("TransmitRulesRefusal() is { } rulesRefusal", down, StringComparison.Ordinal);
            Assert.True(down > 0 && rules > down && refuse > rules && write > refuse,
                "push to talk must ask the radio's reading after its rules and before its key");
            int lockKey = src.IndexOf("public void ToggleLock()", StringComparison.Ordinal);
            int lockRefuse = src.IndexOf("RefuseFromTheRadiosReading(\"the lock key\", held: false)", lockKey, StringComparison.Ordinal);
            int enter = src.IndexOf("EnterLocked();", lockKey, StringComparison.Ordinal);
            Assert.True(lockKey > 0 && lockRefuse > lockKey && enter > lockRefuse,
                "the lock key must ask the radio's reading before it locks");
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
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 5000, out string why));   // the radio's copy at the unkey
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
        public void A_warning_held_back_for_a_watch_with_no_verdict_is_handed_back_once()
        {
            // Repair round 1: a short press released before its answer used to
            // lose the radio's warning, held back for a watch that then ended
            // silently.
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 1004, out _));
            TuneReading? held = notice.WatchClosedUnanswered();
            Assert.Equal(Refusing, held);
            Assert.False(notice.RadioWarningShouldSpeak(Refusing, 1500, out string why));   // the unkey's copy: already said
            Assert.Contains("already", why);
            notice.WatchOpened(5000);
            Assert.Null(notice.WatchClosedUnanswered());                                  // control: nothing was held back
        }

        [Fact]
        public void A_held_back_warning_belongs_to_its_request_and_is_dropped_when_the_watch_answers()
        {
            // Repair round 2 (Codex's re-check): the radio recovering to Ready
            // before a short press's watch ends no longer drops the warning
            // that press provoked; the press is still told why it did not
            // transmit. Round 1 dropped it here.
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            notice.RadioWarningShouldSpeak(Refusing, 1004, out _);
            notice.InterlockReported(Ready);                                              // moved into the band
            Assert.Equal(Refusing, notice.WatchClosedUnanswered());
            Assert.Null(notice.WatchClosedUnanswered());                                  // said once

            notice.WatchOpened(5000);
            notice.RadioWarningShouldSpeak(Refusing, 5004, out _);
            notice.WatchClosed(saidRefusal: false);                                       // the watch had its own verdict
            notice.WatchOpened(9000);
            Assert.Null(notice.WatchClosedUnanswered());
        }

        [Fact]
        public void Opening_again_while_open_keeps_a_warning_already_held_back()
        {
            // A host that opens the notice before its keying write and its watch
            // after it (the tune carrier, repair round 1).
            var notice = new TransmitRefusalNotice();
            notice.WatchOpened(1000);
            notice.RadioWarningShouldSpeak(Refusing, 1004, out _);
            notice.WatchOpened(1010);
            Assert.Equal(Refusing, notice.WatchClosedUnanswered());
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
            string confirms = SourceMember.CSharp(rig, "public bool RadioConfirmsOurKey");
            // An actual Transmitting report on our account (repair round 1), not
            // the busy reading, which admits PTTRequested and UnkeyRequested.
            Assert.Contains("if (!Transmit) return false;", confirms);
            Assert.Contains("return now.Transmitting && !now.AnotherClient;", confirms);
            Assert.DoesNotContain("RadioInterlockReportsTransmit", confirms.Substring(confirms.IndexOf('{')));
        }

        [Fact]
        public void The_health_tick_steps_the_push_to_talk_answer_on_every_road_and_after_the_cut()
        {
            // The line that makes the push to talk answer run in the app (the
            // second check's M1: nothing pinned it). Until #1470's repair round 5
            // it was the tick's first line; now the reflected-power cut is judged
            // and asked first, so the watch is stepped on each of the tick's
            // roads: the idle return that stops the timer (a key released before
            // its answer is still abandoned there), the no-rig return, and after
            // the cut. The cut-first order's behaviour is JJFlexWpf.Tests'
            // ControllerDropBlockedTraceTests.
            string src = Read("JJFlexWpf/PttSafetyController.cs");
            string tick = SourceMember.CSharp(src, "private void AlcTimerTick(object? sender, EventArgs e)");
            int idle = tick.IndexOf("if (State == PttState.Idle && !ExternalTransmitWatch)", StringComparison.Ordinal);
            Assert.True(idle > 0, "the tick's idle return is not where this test reads it");
            int idleStep = tick.IndexOf("StepRadioRefusalWatch();", idle, StringComparison.Ordinal);
            int idleStop = tick.IndexOf("_alcTimer?.Stop();", idle, StringComparison.Ordinal);
            Assert.True(idleStep > idle && idleStep < idleStop, "the idle return no longer steps the radio's answer before it stops the timer");
            Assert.Contains("if (rig == null) { StepRadioRefusalWatch(); return; }", tick, StringComparison.Ordinal);
            int cut = tick.IndexOf("CutOnReflectedPower(rig, out", StringComparison.Ordinal);
            int step = tick.IndexOf("StepRadioRefusalWatch();", cut, StringComparison.Ordinal);
            int warn = tick.IndexOf("WarnOnReflectedPower(rig,", StringComparison.Ordinal);
            Assert.True(cut > idle && step > cut && warn > step, "the tick no longer judges the cut, then steps the answer, then warns");
        }

        [Fact]
        public void Every_host_opens_the_notice_before_its_keying_write()
        {
            // Repair round 1 (the second check's N2): the radio's warning comes
            // about 4 ms after the key, and a notice opened after the write could
            // let it be said, then said again by the watch.
            string ptt = Read("JJFlexWpf/PttSafetyController.cs");
            string down = SourceMember.CSharp(ptt, "public void PttDown()");
            Assert.True(down.IndexOf("OpenRadioRefusalWatch();", StringComparison.Ordinal) is int o && o > 0
                        && o < down.IndexOf("SetTx(true);", StringComparison.Ordinal), "push to talk opens its watch after the write");
            string locked = SourceMember.CSharp(ptt, "private void EnterLocked()");
            Assert.True(locked.IndexOf("if (fromIdle) OpenRadioRefusalWatch();", StringComparison.Ordinal) is int l && l > 0
                        && l < locked.IndexOf("SetTx(true);", StringComparison.Ordinal), "the lock opens its watch after the write");

            string main = Read("JJFlexWpf/MainWindow.xaml.cs");
            string toggle = SourceMember.CSharp(main, "public void ToggleTuneCarrier()");
            Assert.True(toggle.IndexOf("if (newState) RigControl.RefusalNotice.WatchOpened(", StringComparison.Ordinal) is int t && t > 0
                        && t < toggle.IndexOf("RigControl.TxTune = newState;", StringComparison.Ordinal), "the tune carrier opens the notice after the write");
        }

        [Fact]
        public void Every_release_is_counted_before_its_OFF_is_queued()
        {
            // #1419, repair round 3 (Codex's re-check): a release counted after
            // its OFF was queued let a prompt OFF, and the receive it provoked,
            // be read before the count moved, so the carrier's fall was taken
            // for the radio ending the transmission on its own.
            void CountedFirst(string file, string signature, string enqueue, string? after = null)
            {
                string src = Read(file);
                int from = after == null ? 0 : src.IndexOf(after, StringComparison.Ordinal);
                Assert.True(from >= 0, file + ": " + after + " not found");
                string body = SourceMember.CSharp(src, signature, from);
                int counted = body.IndexOf("NoteKeyOffAsked();", StringComparison.Ordinal);
                int queued = body.IndexOf(enqueue, StringComparison.Ordinal);
                Assert.True(queued > 0, signature + ": its OFF is not where this test reads it");
                Assert.True(counted > 0 && counted < queued, signature + " queues its OFF before counting the release");
            }
            // The Transmit setter's OFF is EnqueueOwnKeyRelease since repair round 8 (#1442).
            Assert.Contains("EnqueueOwnKeyRelease();", SourceMember.CSharp(Read("Radios/FlexBase.cs"), "public bool Transmit", Read("Radios/FlexBase.cs").IndexOf("private bool _Transmit;", StringComparison.Ordinal)));
            CountedFirst("Radios/FlexBase.OwnRelease.cs", "private void EnqueueOwnKeyRelease()", "q.Enqueue((FunctionDel)");
            CountedFirst("Radios/FlexBase.PinnedWrites.cs", "public void TransmitAdmitted(object admission, bool value, string what)", "q.Enqueue((FunctionDel)");
            CountedFirst("Radios/FlexBase.TeardownUnkey.cs", "public void UnkeyOwnCarrier(string why)", "q.Enqueue((FunctionDel)");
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
            // Its notice is opened before the write (repair round 1).
            int notice = press.IndexOf("RigControl.RefusalNotice.WatchOpened(", StringComparison.Ordinal);
            Assert.True(notice > 0 && notice < latch, "the automatic tuner's start opens the notice after its write");
            string body = SourceMember.CSharp(main, "private void WatchAtuStartForRefusal()");
            Assert.Contains("new Radios.TransmitRefusalWatch(", body);
            Assert.Contains("Radios.TuneAnswer.NotKeyedSentence(answer.Last, tune: true)", body);   // the tuner says the Tune form (#1462)
            Assert.Contains("rig.FlexTunerOn = false;", body);   // the key for the tuner is not left asked for
        }
    }
}
