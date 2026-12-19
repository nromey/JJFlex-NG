#nullable enable
using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// FlexBase, whether the radio has told us its powers on this connection
    /// (#859), so a value can be saved to be put back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Two things read as a report and neither is one.</b>
    /// </para>
    /// <para>
    /// FlexLib raises the same <c>RFPower</c> and <c>TunePower</c> changes from
    /// its local setter, before any reply, as from a status line. It does so
    /// synchronously on the caller's thread and nothing in the event tells them
    /// apart, so a write of ours marks itself (<see cref="OurPowerWrite"/>) and
    /// anything not so marked came from a status line. No vendor change. The
    /// writes in <c>XmitPower</c> and <c>TunePower</c> are the only ones in the
    /// tree, and a test holds that. The app's own transmit profile selections
    /// are marked the same way.
    /// </para>
    /// <para>
    /// And the first status lines are placeholders. Measured on fifteen real
    /// connects, a 6300 over SmartLink and an 8600: the radio sends
    /// <c>rfpower=0 tunepower=0</c> several times from about 100 ms after the
    /// connect, then the real pair, and within 16 ms of that, never before it,
    /// its transmit profile selection. A radio really at zero reports the same
    /// zeros, and only the selection tells them apart. So a zero counts once the
    /// selection has come; anything else counts as soon as it arrives, because a
    /// placeholder is always zero.
    /// </para>
    /// <para>
    /// Tune power rides the same status line as RF power: the two trace within
    /// a millisecond on every connect read. It has its own fact anyway, because
    /// a dummy load saves both.
    /// </para>
    /// <para>
    /// <b>The profile selection is not guaranteed, so time also closes it.</b> A
    /// radio at zero with no transmit profile selected would otherwise be
    /// refused for good, and FlexLib raises no event when a reconnect reports the
    /// selection it already holds. So a zero also counts
    /// <see cref="PlaceholderWindowMs"/> after the first report. Nothing else
    /// waits for this: it is read when a check asks.
    /// </para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>
        /// How long a zero stays a possible placeholder. The longest gap read
        /// from first report to real report is 3.3 seconds, over fifteen
        /// connects, most of them under 1.9. Three times that, because a slow
        /// SmartLink path is the one that would run long. It costs only a wait
        /// on a radio at zero with no profile selected. A real report later than
        /// this would be saved as a zero.
        /// </summary>
        public const int PlaceholderWindowMs = 10_000;

        [ThreadStatic] private static int _ourPowerWrites;

        // Zero means none yet; TickCount64 is not zero on a running machine.
        private long _firstPowerReportMs;

        /// <summary>The clock the window is timed by. For tests.</summary>
        internal Func<long> PowerReportClock { get; set; } = () => Environment.TickCount64;

        private void NoteFirstPowerReport() =>
            System.Threading.Interlocked.CompareExchange(ref _firstPowerReportMs, PowerReportClock(), 0);

        private bool ZeroCanBeBelieved
        {
            get
            {
                if (_transmitProfileHeard) return true;
                long first = System.Threading.Interlocked.Read(ref _firstPowerReportMs);
                return first != 0 && PowerReportClock() - first >= PlaceholderWindowMs;
            }
        }

        private volatile bool _rfPowerHeard, _rfPowerSeenNonZero;
        private volatile bool _tunePowerHeard, _tunePowerSeenNonZero;
        private volatile bool _transmitProfileHeard;

        private sealed class PowerWriteMark : IDisposable
        {
            public PowerWriteMark() => _ourPowerWrites++;
            public void Dispose() => _ourPowerWrites--;
        }

        /// <summary>Around FlexLib's optimistic power setter, whose change event is ours and not the radio's.</summary>
        private static IDisposable OurPowerWrite() => new PowerWriteMark();

        /// <summary>
        /// The app's own publication of a value into FlexLib's cache (a write the
        /// radio accepted, or the cache put back after one it refused), marked as
        /// ours, so its change event is never counted as the radio's report (repair
        /// round 5, item 1). The one way the app writes FlexLib's cache, and a test
        /// holds that.
        /// </summary>
        /// <remarks>
        /// Codex's re-check of round 4: 80 is sent on 20 m; in the segment the hold
        /// sends 9 while the cache reads 80; the 80 is accepted, a genuine 80 arrives,
        /// and then the 9 is accepted. That status came between the 9's send and its
        /// answer, so the radio may still be at 80, and the acceptance is rightly
        /// kept unsettled. But the cache publication after it still read 80, the
        /// value it was taken at, so FlexLib's parser took the 9 and raised its
        /// change unmarked; the property handler counted the app's own 9 as a
        /// genuine report, which settled everything at 9, and the backstop admitted.
        /// </remarks>
        private static string PublishIntoFlexLibCache(Radio radio, Listenback.SavedRadioSetting write, string? cachedBefore)
        {
            using (OurPowerWrite()) return Listenback.FlexLibRestoreCache.Accept(radio, write, cachedBefore!);
        }

        private void NoteRfPowerEvent(int value)
        {
            if (_ourPowerWrites > 0) return;
            NoteFirstPowerReport();
            _rfPowerHeard = true;
            if (value != 0) _rfPowerSeenNonZero = true;
            NoteRadioPowerWord(true, value);
        }

        private void NoteTunePowerEvent(int value)
        {
            if (_ourPowerWrites > 0) return;
            NoteFirstPowerReport();
            _tunePowerHeard = true;
            if (value != 0) _tunePowerSeenNonZero = true;
            NoteRadioPowerWord(false, value);
        }

        // ---- The radio's own word on the two powers (repair round 2, item 2) ----
        //
        // FlexLib's cache moves the moment a setter writes, before the radio has
        // answered, and keeps the value when the radio refuses it: Codex's check
        // had the radio refuse the hold's 9 and then an ordinary 5, and the cache
        // read 5 while the radio stayed at 100, so the key-down backstop admitted.
        // The backstop reads THIS instead: the last value the radio reported in a
        // status line, or accepted in a reply to a write of ours. -1 is none.

        //
        // Two orders, kept apart (repair round 3, item 1). Codex's re-check sent 5
        // and then 80 on an uncapped band before either reply; the radio accepted
        // both, in order, with no power status between. Both writes had captured
        // the same report count, the acceptance of 5 counted as a report, and the
        // acceptance of 80 was then thrown away as "older than a report": the word
        // read 5 while the radio was at 80, and in the segment, with the hold's
        // correction refused, the backstop admitted a key at a real 80.
        //
        // So the genuine status reports are counted on their own, and the writes
        // carry their own send order: an acceptance counts when no genuine report
        // of that power arrived after it went out, and when no NEWER write's
        // acceptance has already counted. And until a write is answered it may be
        // on the radio, so the backstop reads the highest of the word and every
        // write still out (an unanswered raise never leaves the word lower than
        // what may be on the radio).

        //
        // And a report between a write's send and its acceptance does not order
        // them (repair round 4, item 1). Codex's re-check of round 3: 4 and 80 go
        // out, 4 is accepted, a genuine 5 arrives, then 80 is accepted with no
        // further status. The 5 may describe the radio before the 80 took effect,
        // so the radio may be at 80; the old rule threw the acceptance away and
        // the backstop admitted a key at 5. Such an acceptance is kept as
        // UNSETTLED: the word stays the report, but the highest the radio may be
        // at counts the write too, until something orders the two: a genuine
        // report after the acceptance (the radio answers in order, so it is newer
        // than both), or a newer write of ours accepted. Elapsed time orders
        // nothing, so no raise is dropped for being old: an unanswered write
        // counts until it is answered or a newer write of ours is accepted.

        //
        // And no report retires an unanswered write, not even one equal to it
        // (repair round 5, item 2). Codex's re-check of round 4: 80 goes out and
        // is not answered; five seconds on, a genuine 80 arrives and then a 5,
        // both before the answer. The 80 report retired the 80 as "no raise above
        // this report", and the 5 then left the backstop admitting at 5 with the
        // 80 still out. A matching status can describe a value something else
        // set before our command took effect; it proves nothing about the write.
        // So an unanswered write keeps counting until its own answer, a newer
        // write of ours accepted, or the disconnect.

        private sealed class RadioPowerWordState
        {
            public int Word = -1;
            /// <summary>The word is the radio's acceptance of a write of ours, not a
            /// status report, so a zero in it is no placeholder (repair round 6, item 3).</summary>
            public bool WordIsAcceptance;
            public long Reports, Sends, AcceptedSend;
            public readonly System.Collections.Generic.Dictionary<long, int> Out = new();
            /// <summary>Writes accepted with a genuine report between their send and
            /// their acceptance: possibly on the radio, by send order (repair round 4, item 1).</summary>
            public readonly System.Collections.Generic.Dictionary<long, int> Unsettled = new();
        }

        /// <summary>A power write of ours on its way to the radio: which power, the
        /// value, its place in the send order, and the genuine reports counted when it went out.</summary>
        internal sealed record PowerWriteTicket(bool Rf, int Value, long Send, long ReportsAtSend);

        private readonly RadioPowerWordState _rfWord = new(), _tuneWord = new();

        private RadioPowerWordState WordOf(bool rf) => rf ? _rfWord : _tuneWord;

        /// <summary>A genuine status report of this power: the radio's word now.</summary>
        /// <remarks>A report equal to a word the radio gave by accepting a write of
        /// ours confirms that acceptance, and the word keeps its provenance (repair
        /// round 7, item 3). Codex's re-check of round 6: an uncontested accepted
        /// zero, then a matching status zero, made the zero a possible placeholder
        /// again, so the field forgot it and the same zero was sent again.</remarks>
        private void NoteRadioPowerWord(bool rf, int value)
        {
            var s = WordOf(rf);
            lock (s)
            {
                s.WordIsAcceptance = s.WordIsAcceptance && s.Word == value;
                s.Word = value;
                s.Reports++;
                // After every acceptance already counted: newer than all of them.
                // Never after a write still unanswered, whatever this value (repair
                // round 5, item 2): it stays out until its own answer.
                s.Unsettled.Clear();
            }
        }

        private static int? WordValue(RadioPowerWordState s) { lock (s) return s.Word >= 0 ? s.Word : null; }

        /// <summary>Transmit power as the radio last reported or accepted it, in units; null when it has said nothing on this connection.</summary>
        internal int? RfPowerRadioWord => WordValue(_rfWord);

        /// <summary>Tune power, the same way.</summary>
        internal int? TunePowerRadioWord => WordValue(_tuneWord);

        /// <summary>
        /// Transmit power as high as the radio may be at: the radio's word, or a
        /// write of ours still out that is higher (repair round 3, item 1). What
        /// the key-down backstop reads. Null when the radio has said nothing and
        /// nothing is out.
        /// </summary>
        internal int? RfPowerMayBeAt => MayBeAt(_rfWord);

        /// <summary>Tune power, the same way.</summary>
        internal int? TunePowerMayBeAt => MayBeAt(_tuneWord);

        private static int? MayBeAt(RadioPowerWordState s)
        {
            lock (s)
            {
                int best = Math.Max(s.Word, HighestUnsettled(s));
                return best >= 0 ? best : null;
            }
        }

        /// <summary>The highest write of ours that may be on the radio and is not its
        /// word: still out, or accepted unsettled. -1 for none. Under the state's lock.</summary>
        private static int HighestUnsettled(RadioPowerWordState s)
        {
            int best = -1;
            foreach (int o in s.Out.Values) best = Math.Max(best, o);
            foreach (int v in s.Unsettled.Values) best = Math.Max(best, v);
            return best;
        }

        /// <summary>
        /// The power the hold judges, in units (repair round 4, item 1): FlexLib's
        /// cache, or a write of ours that may be on the radio and is higher (still
        /// out, or accepted with a report between that does not order the two). So
        /// a raise that may have landed after an older report is lowered on a capped
        /// place, and the hold's accepted lowering, a newer write, settles it. Never
        /// the radio's word itself: an ordinary lowering of the operator's moves the
        /// cache at once, and the hold must not read the older word over it. Null
        /// while the power is not yet a reading.
        /// </summary>
        private int? PowerTheHoldReads(bool rf)
        {
            if (!(rf ? TransmitPowerReported : TunePowerReported)) return null;
            int cached = rf ? _XmitPower : _TunePower;
            var s = WordOf(rf);
            lock (s) return Math.Max(cached, HighestUnsettled(s));
        }

        /// <summary>
        /// The power a capped place judges, in units (repair round 5, item 3): the
        /// highest the hold reads (<see cref="PowerTheHoldReads"/>) or the radio's
        /// own word, whichever is higher, which is the backstop's reading. Codex's
        /// re-check of round 4: after a confirmed 80, an ordinary 5 sent and not yet
        /// answered while moving into the 9 W segment left the hold reading 5 and
        /// sending nothing, while the backstop still read 80. Judging the place only;
        /// what the hold gives back is <see cref="PowerTheHoldGivesBack"/>, and a
        /// departure still reads <see cref="PowerTheHoldReads"/>, so an operator's
        /// lowering in flight is never read as the hold's own value. Null while the
        /// power is not yet a reading.
        /// </summary>
        private int? PowerTheHoldJudges(bool rf)
        {
            if (PowerTheHoldReads(rf) is not int reads) return null;
            return WordValue(WordOf(rf)) is int word ? Math.Max(reads, word) : reads;
        }

        /// <summary>
        /// The power a lowering records as the one to give back, in units (repair
        /// round 5, item 3): what the radio was confirmed at, never a write of ours
        /// that only may be on it. Codex's re-check of round 4: 80 sent and never
        /// answered while the radio reported 5, then into the segment and the 9
        /// accepted; leaving with no new status wrote the unconfirmed 80 on the band
        /// beyond. The radio's word, or FlexLib's cache when that is lower, so an
        /// operator's lowering already asked for is never undone by a put-back of
        /// the older word; the cache alone while the radio has said nothing. Null
        /// while the power is not yet a reading.
        /// </summary>
        private int? PowerTheHoldGivesBack(bool rf)
        {
            if (!(rf ? TransmitPowerReported : TunePowerReported)) return null;
            int cached = rf ? _XmitPower : _TunePower;
            return WordValue(WordOf(rf)) is int word ? Math.Min(word, cached) : cached;
        }

        /// <summary>
        /// The radio's own word is <paramref name="value"/>, and no write of ours
        /// still out or unsettled may have left it anywhere else (repair round 5,
        /// item 5): a write of the same value has nothing to do.
        /// </summary>
        private bool PowerConfirmedAt(bool rf, int value)
        {
            var s = WordOf(rf);
            lock (s)
            {
                if (s.Word != value || PlaceholderZero(rf, s)) return false;
                foreach (int o in s.Out.Values) if (o != value) return false;
                foreach (int u in s.Unsettled.Values) if (u != value) return false;
                return true;
            }
        }

        /// <summary>
        /// The power the radio is at for a sentence that says so (repair round 5,
        /// item 4): its own word, when nothing of ours higher may be on it. Null
        /// otherwise, and the sentence then says the power is not known: Dummy Load
        /// mode's warning rendered "Transmit power is at zero, so nothing goes out"
        /// from FlexLib's cache while a higher write might be on the radio (Codex's
        /// re-check of round 4).
        /// </summary>
        private int? PowerTheRadioIsSurelyAt(bool rf)
        {
            var s = WordOf(rf);
            lock (s) return s.Word >= 0 && !PlaceholderZero(rf, s) && HighestUnsettled(s) <= s.Word ? s.Word : null;
        }

        /// <summary>
        /// The radio's word is a zero that may be one of the connect's placeholders
        /// (repair round 6, item 3): reported, not accepted from a write of ours, and
        /// not yet established by evidence (a non-zero seen, or the transmit profile
        /// heard; never elapsed time). Codex's re-check of round 5: a provisional
        /// startup tune zero became the radio's word, so Dummy Load mode's warning
        /// said "zero, so nothing goes out" from it and a write of zero was skipped as
        /// already there. A placeholder is not the radio's word for a sentence or a
        /// skipped write. Under the state's lock.
        /// </summary>
        private bool PlaceholderZero(bool rf, RadioPowerWordState s) =>
            s.Word == 0 && !s.WordIsAcceptance && !(rf ? TransmitZeroIsEstablished : TuneZeroIsEstablished);

        /// <summary>
        /// The power the radio itself last reported or accepted, in units, for a
        /// power field's refusal (repair round 3, item 3): never FlexLib's cache,
        /// which shows a write before the radio has taken it. Null when the radio
        /// has said nothing on this connection.
        /// </summary>
        public int? PowerTheRadioConfirmed(bool tune)
        {
            // A placeholder zero is not the radio's word, so a field's refusal never
            // says "held at zero" from one (repair round 6, item 3).
            var s = WordOf(!tune);
            lock (s) return s.Word >= 0 && !PlaceholderZero(!tune, s) ? s.Word : null;
        }

        /// <summary>The highest the radio may be at, counting writes of ours not yet answered (<see cref="RfPowerMayBeAt"/>).</summary>
        public int? PowerTheRadioMayBeAt(bool tune) => tune ? TunePowerMayBeAt : RfPowerMayBeAt;

        /// <summary>
        /// A power write of ours is going out (<paramref name="write"/>): it gets
        /// its place in the send order and counts as possibly on the radio until it
        /// is answered. Null for any other write. Every ticket is ended by
        /// <see cref="NoteRadioTookPower"/> or <see cref="NotePowerWriteAnswered"/>.
        /// </summary>
        private PowerWriteTicket? PowerWriteGoingOut(Listenback.SavedRadioSetting write)
        {
            if (write?.StatusPrefix != "transmit" || write.StatusKey is not ("rfpower" or "tunepower")) return null;
            if (!int.TryParse(write.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value)) return null;
            bool rf = write.StatusKey == "rfpower";
            var s = WordOf(rf);
            lock (s)
            {
                long send = ++s.Sends;
                s.Out[send] = value;
                return new PowerWriteTicket(rf, value, send, s.Reports);
            }
        }

        /// <summary>
        /// The radio accepted a power write of ours. It is no longer out, nor is any
        /// older write: the radio answers in order, so an earlier one is behind it,
        /// and so is any older acceptance still unsettled. A write sent after it and
        /// already accepted is newer, and this changes nothing. Otherwise its value
        /// is the radio's word, unless a genuine report came between its send and
        /// now: that report may describe the radio before this write took effect,
        /// so the word stays the report and this value stays possibly on the radio
        /// until a later report or a newer acceptance orders them (repair round 4, item 1).
        /// </summary>
        private void NoteRadioTookPower(Listenback.SavedRadioSetting write, PowerWriteTicket? ticket)
        {
            if (ticket == null) return;
            var s = WordOf(ticket.Rf);
            lock (s)
            {
                foreach (var older in System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(s.Out.Keys, k => k <= ticket.Send)))
                    s.Out.Remove(older);
                if (ticket.Send <= s.AcceptedSend) return;
                foreach (var older in System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(s.Unsettled.Keys, k => k < ticket.Send)))
                    s.Unsettled.Remove(older);
                s.AcceptedSend = ticket.Send;
                if (s.Reports != ticket.ReportsAtSend)
                {
                    if (ticket.Value != s.Word) s.Unsettled[ticket.Send] = ticket.Value;
                    return;
                }
                s.Word = ticket.Value;
                s.WordIsAcceptance = true;
            }
        }

        /// <summary>A power write of ours was refused, or never went out: it is no longer possibly on the radio.</summary>
        private void NotePowerWriteAnswered(PowerWriteTicket? ticket)
        {
            if (ticket == null) return;
            var s = WordOf(ticket.Rf);
            lock (s) s.Out.Remove(ticket.Send);
        }

        /// <summary>
        /// The power writes of ours a raw command line carries, read from the very
        /// string sent, in the form <see cref="PowerWriteGoingOut"/> tickets (Sprint
        /// 49's merge into main, repair 1). For a raw sender that forms its own line
        /// on the queue (the off-air take's power setup, through
        /// <c>LoopbackRadioCommandAsync</c>), so lane B's ledger hears every power
        /// that line writes, read by the same grammar the check's power notices
        /// read (<c>CheckPowerClaim.PowerRoute.Classify</c>). Empty for a line that
        /// writes no readable transmit or tune power.
        /// </summary>
        /// <remarks>
        /// Why a second entry point beside <see cref="PowerWriteGoingOut"/> rather
        /// than a caller building the write: the raw sender is shared, and its line
        /// is formed where it is sent (the power ceiling asked at the send), so
        /// only the sender holds the exact string. Codex's merge check: the raw
        /// setup's accepted 1 W with no status echo left this ledger at 0, so a
        /// later ceiling of 0 sent no lowering and the check's key went out at 1.
        /// </remarks>
        private static Listenback.SavedRadioSetting[] PowerWritesIn(string command)
        {
            if (string.IsNullOrWhiteSpace(command) || CheckPowerClaim.PowerRoute.Classify(command) is not { } change)
                return Array.Empty<Listenback.SavedRadioSetting>();
            var writes = new System.Collections.Generic.List<Listenback.SavedRadioSetting>(2);
            if (change.Rf is int rf)
            {
                string v = rf.ToString(System.Globalization.CultureInfo.InvariantCulture);
                writes.Add(RadioWrite("rf-power", command, "transmit", "rfpower", v));
            }
            if (change.Tune is int tune)
            {
                string v = tune.ToString(System.Globalization.CultureInfo.InvariantCulture);
                writes.Add(RadioWrite("tune-power", command, "transmit", "tunepower", v));
            }
            return writes.ToArray();
        }

        private void ForgetRadioPowerWords()
        {
            foreach (var s in new[] { _rfWord, _tuneWord })
                lock (s) { s.Word = -1; s.WordIsAcceptance = false; s.Out.Clear(); s.Unsettled.Clear(); s.AcceptedSend = s.Sends; }
        }

        private void NoteTransmitProfileEvent(string? selection)
        {
            if (_ourPowerWrites == 0 && !string.IsNullOrEmpty(selection)) _transmitProfileHeard = true;
        }

        private void ForgetPowerReports()
        {
            _rfPowerHeard = _rfPowerSeenNonZero = false;
            _tunePowerHeard = _tunePowerSeenNonZero = false;
            _transmitProfileHeard = false;
            System.Threading.Interlocked.Exchange(ref _firstPowerReportMs, 0);
            ForgetRadioPowerWords();
            // The transmit holds' records are this connection's only.
            ForgetTransmitHolds();
        }

        /// <summary>
        /// The radio has told us its transmit power on this connection, so
        /// <see cref="XmitPower"/> is a reading. Nothing may save the value as a
        /// prior, or act on it being zero, until this is true.
        /// </summary>
        public bool TransmitPowerReported => _rfPowerHeard && (_rfPowerSeenNonZero || ZeroCanBeBelieved);

        /// <summary>The same for <see cref="TunePower"/>.</summary>
        public bool TunePowerReported => _tunePowerHeard && (_tunePowerSeenNonZero || ZeroCanBeBelieved);

        /// <summary>Everything a check can save to put back is a reading.</summary>
        public bool CheckPowersReported => TransmitPowerReported && TunePowerReported;

        // Evidence, never elapsed time. The window above is fit for a check, which
        // only saves a value; it must not refuse a key. A radio really at zero
        // with no transmit profile keys as it always has, and nothing goes out.
        private bool TransmitZeroIsEstablished => _rfPowerHeard && (_rfPowerSeenNonZero || _transmitProfileHeard);
        private bool TuneZeroIsEstablished => _tunePowerHeard && (_tunePowerSeenNonZero || _transmitProfileHeard);

        /// <summary>
        /// An operator's press that would transmit refuses here. Read by the
        /// doors, not by the setters: a check's own keying and the Fix tool's
        /// are not presses, and Test your microphone stays at zero by ruling.
        /// </summary>
        public bool TransmitPressRefused => RadioPowerFloor.RefusesPress(RadioModel, TransmitZeroIsEstablished, XmitPower);

        /// <summary>The same for a press that would start a tune, which reads tune power.</summary>
        public bool TunePressRefused => RadioPowerFloor.RefusesPress(RadioModel, TuneZeroIsEstablished, TunePower);
    }
}
