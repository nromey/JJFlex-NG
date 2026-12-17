#nullable enable
using System;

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

        private sealed class RadioPowerWordState
        {
            public int Word = -1;
            public long Reports, Sends, AcceptedSend;
            public readonly System.Collections.Generic.Dictionary<long, (int Value, long SentMs)> Out = new();
        }

        /// <summary>A power write of ours on its way to the radio: which power, the
        /// value, its place in the send order, and the genuine reports counted when it went out.</summary>
        internal sealed record PowerWriteTicket(bool Rf, int Value, long Send, long ReportsAtSend);

        /// <summary>
        /// How long an unanswered write still counts as possibly on the radio once a
        /// genuine report has come in after it. The radio answers in order and in
        /// milliseconds; a write unanswered this long, with the radio reporting
        /// since, is taken as superseded by that report, so one lost reply cannot
        /// hold the backstop against the radio's own word for the rest of the connection.
        /// </summary>
        internal const int UnansweredPowerWriteMs = 5_000;

        private readonly RadioPowerWordState _rfWord = new(), _tuneWord = new();

        private RadioPowerWordState WordOf(bool rf) => rf ? _rfWord : _tuneWord;

        /// <summary>A genuine status report of this power: the radio's word now.</summary>
        private void NoteRadioPowerWord(bool rf, int value)
        {
            var s = WordOf(rf);
            long now = PowerReportClock();
            lock (s)
            {
                s.Word = value;
                s.Reports++;
                // A write long unanswered, with the radio reporting since, is superseded.
                foreach (var stale in System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(s.Out, o => now - o.Value.SentMs >= UnansweredPowerWriteMs)))
                    s.Out.Remove(stale.Key);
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
                int best = s.Word;
                foreach (var o in s.Out.Values) best = Math.Max(best, o.Value);
                return best >= 0 ? best : null;
            }
        }

        /// <summary>
        /// The power the radio itself last reported or accepted, in units, for a
        /// power field's refusal (repair round 3, item 3): never FlexLib's cache,
        /// which shows a write before the radio has taken it. Null when the radio
        /// has said nothing on this connection.
        /// </summary>
        public int? PowerTheRadioConfirmed(bool tune) => tune ? TunePowerRadioWord : RfPowerRadioWord;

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
            long now = PowerReportClock();
            lock (s)
            {
                long send = ++s.Sends;
                s.Out[send] = (value, now);
                return new PowerWriteTicket(rf, value, send, s.Reports);
            }
        }

        /// <summary>
        /// The radio accepted a power write of ours: its value is the radio's word,
        /// unless a genuine report of the same power arrived since it went out
        /// (which is newer), or a write sent after it has already been accepted
        /// (which is newer too). Either way it is no longer out, nor is any older
        /// write: the radio answers in order, so an earlier one is behind it.
        /// </summary>
        private void NoteRadioTookPower(Listenback.SavedRadioSetting write, PowerWriteTicket? ticket)
        {
            if (ticket == null) return;
            var s = WordOf(ticket.Rf);
            lock (s)
            {
                foreach (var older in System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(s.Out.Keys, k => k <= ticket.Send)))
                    s.Out.Remove(older);
                if (s.Reports != ticket.ReportsAtSend || ticket.Send <= s.AcceptedSend) return;
                s.Word = ticket.Value;
                s.AcceptedSend = ticket.Send;
            }
        }

        /// <summary>A power write of ours was refused, or never went out: it is no longer possibly on the radio.</summary>
        private void NotePowerWriteAnswered(PowerWriteTicket? ticket)
        {
            if (ticket == null) return;
            var s = WordOf(ticket.Rf);
            lock (s) s.Out.Remove(ticket.Send);
        }

        private void ForgetRadioPowerWords()
        {
            foreach (var s in new[] { _rfWord, _tuneWord })
                lock (s) { s.Word = -1; s.Out.Clear(); s.AcceptedSend = s.Sends; }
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
