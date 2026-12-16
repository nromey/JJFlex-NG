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

        private int _rfRadioWord = -1, _tuneRadioWord = -1;
        private long _rfRadioReports, _tuneRadioReports;

        private void NoteRadioPowerWord(bool rf, int value)
        {
            if (rf) { System.Threading.Volatile.Write(ref _rfRadioWord, value); System.Threading.Interlocked.Increment(ref _rfRadioReports); }
            else { System.Threading.Volatile.Write(ref _tuneRadioWord, value); System.Threading.Interlocked.Increment(ref _tuneRadioReports); }
        }

        /// <summary>Transmit power as the radio last reported or accepted it, in units; null when it has said nothing on this connection.</summary>
        internal int? RfPowerRadioWord => System.Threading.Volatile.Read(ref _rfRadioWord) is int v && v >= 0 ? v : null;

        /// <summary>Tune power, the same way.</summary>
        internal int? TunePowerRadioWord => System.Threading.Volatile.Read(ref _tuneRadioWord) is int v && v >= 0 ? v : null;

        /// <summary>How many reports of this power have arrived, taken when a write goes out.</summary>
        private long RadioPowerReports(bool rf) => rf ? System.Threading.Interlocked.Read(ref _rfRadioReports) : System.Threading.Interlocked.Read(ref _tuneRadioReports);

        /// <summary>
        /// The radio accepted a power write of ours (<paramref name="write"/>): its
        /// value is the radio's word, unless a report of the same power has arrived
        /// since the write went out (<paramref name="reportsAtSend"/>), which is
        /// newer. Any other write is ignored.
        /// </summary>
        private void NoteRadioTookPower(Listenback.SavedRadioSetting write, long reportsAtSend)
        {
            if (write == null || write.StatusPrefix != "transmit") return;
            bool rf = write.StatusKey == "rfpower";
            if (!rf && write.StatusKey != "tunepower") return;
            if (!int.TryParse(write.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value)) return;
            if (RadioPowerReports(rf) != reportsAtSend) return;
            NoteRadioPowerWord(rf, value);
        }

        /// <summary>For a write about to go out: the report count of the power it writes, or -1 for any other write.</summary>
        private long RadioPowerReportsFor(Listenback.SavedRadioSetting write) =>
            write?.StatusPrefix == "transmit" && write.StatusKey is "rfpower" or "tunepower" ? RadioPowerReports(write.StatusKey == "rfpower") : -1;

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
            System.Threading.Volatile.Write(ref _rfRadioWord, -1);
            System.Threading.Volatile.Write(ref _tuneRadioWord, -1);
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
