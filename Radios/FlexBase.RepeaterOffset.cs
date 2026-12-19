#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using JJTrace;
using Flex.Util;

namespace Radios
{
    /// <summary>
    /// What a repeater offset change came to (#1288): the direction now set,
    /// the size it uses in kilohertz, and whether that size was the band's
    /// customary one or was missing altogether.
    /// </summary>
    /// <param name="Direction">The direction set on the slice. Off when a size
    /// was needed and none was known (<paramref name="SizeNotSet"/>).</param>
    /// <param name="SizeKHz">The offset size in kilohertz. With the direction
    /// off it is 0, except when the size itself was just typed
    /// (<see cref="FlexBase.SetRepeaterOffsetSize"/>): stored, for the next
    /// plus or minus.</param>
    /// <param name="SizeIsBandDefault">The slice had no size of its own, so the
    /// band's customary offset was used (decision 2), and set on the slice.</param>
    /// <param name="SizeNotSet">Plus or minus was asked for with no size on the
    /// slice and no customary size for the band (6 m, or outside every band
    /// with one): the radio is left simplex (decision 2).</param>
    public readonly record struct RepeaterOffsetOutcome(
        FlexBase.OffsetDirections Direction, int SizeKHz, bool SizeIsBandDefault, bool SizeNotSet);

    public partial class FlexBase
    {
        // ────────────────────────────────────────────────────────────────
        //  #1288: the repeater offset really moves the transmit frequency
        // ────────────────────────────────────────────────────────────────
        //
        // Measured on an 8600 (2026-11-23 and 2026-11-24 readings): the radio
        // moves the transmit frequency by the slice's TXOffsetFreq (signed MHz)
        // and by nothing else; the direction and FMRepeaterOffsetFreq are
        // "just stored in the radio and acted upon in the client by setting the
        // TXOffsetFreq" (FlexLib's own comment, unchanged in 4.3.19). So every
        // change the operator makes to the direction or the size sets
        // TXOffsetFreq here, as SmartSDR's UpdateTXOffsetFreq does.

        /// <summary>The largest size the Offset field takes, in kilohertz: five
        /// typed digits. Wider than any repeater split in use (70 cm is 5 MHz
        /// in the US and 7.6 MHz in Europe; 23 cm is 12 MHz).</summary>
        public const int MaxRepeaterOffsetKHz = 99_999;

        /// <summary>
        /// The band's customary repeater offset in kilohertz, or null where
        /// there is none to assume (ruled by Noel 2026-11-24, decision 2):
        /// 10 m 100 kHz; 2 m 600 kHz and 70 cm 5 MHz, reached through a
        /// transverter. On 6 m there is NO default: the splits vary by region
        /// too much to guess. Pure.
        /// </summary>
        /// <remarks>Band edges are the US amateur allocations: 10 m 28.0 to
        /// 29.7 MHz, 2 m 144 to 148 MHz, 70 cm 420 to 450 MHz.</remarks>
        public static int? BandDefaultRepeaterOffsetKHz(ulong sliceHz)
        {
            if (sliceHz >= 28_000_000UL && sliceHz <= 29_700_000UL) return 100;
            if (sliceHz >= 144_000_000UL && sliceHz <= 148_000_000UL) return 600;
            if (sliceHz >= 420_000_000UL && sliceHz <= 450_000_000UL) return 5_000;
            return null;
        }

        /// <summary>
        /// The slice's <c>TXOffsetFreq</c>, signed MHz, for a direction and a
        /// size: plus the size for plus, minus it for minus, 0 for off. Pure.
        /// </summary>
        public static double SignedTxOffsetMhz(OffsetDirections direction, int sizeKHz)
        {
            double mhz = Math.Abs(sizeKHz) / 1000d;
            return direction switch
            {
                OffsetDirections.plus => mhz,
                OffsetDirections.minus => -mhz,
                _ => 0d,
            };
        }

        /// <summary>
        /// What setting <paramref name="asked"/> comes to on a slice holding
        /// <paramref name="storedSizeKHz"/> at <paramref name="sliceHz"/>.
        /// Pure. Off always succeeds, with no size in force (0). Plus or minus uses the slice's own size,
        /// else the band's customary one, else is refused as size not set and
        /// comes to off: the radio stays simplex.
        /// </summary>
        public static RepeaterOffsetOutcome PlanRepeaterOffset(OffsetDirections asked, int storedSizeKHz, ulong sliceHz)
        {
            if (asked != OffsetDirections.plus && asked != OffsetDirections.minus)
                return new RepeaterOffsetOutcome(OffsetDirections.off, 0, false, false);
            if (storedSizeKHz > 0)
                return new RepeaterOffsetOutcome(asked, storedSizeKHz, false, false);
            int? fallback = BandDefaultRepeaterOffsetKHz(sliceHz);
            return fallback is int size
                ? new RepeaterOffsetOutcome(asked, size, true, false)
                : new RepeaterOffsetOutcome(OffsetDirections.off, 0, false, true);
        }

        /// <summary>The slice's stored size, <c>FMRepeaterOffsetFreq</c> (MHz), in kilohertz, rounded.</summary>
        internal static int StoredSizeKHz(double fmRepeaterOffsetMhz)
        {
            if (double.IsNaN(fmRepeaterOffsetMhz) || double.IsInfinity(fmRepeaterOffsetMhz)) return 0;
            double khz = Math.Round(Math.Abs(fmRepeaterOffsetMhz) * 1000d, MidpointRounding.AwayFromZero);
            return khz > MaxRepeaterOffsetKHz ? MaxRepeaterOffsetKHz : (int)khz;
        }

        /// <summary>The longest offset size the Offset field takes, in digits
        /// (<see cref="MaxRepeaterOffsetKHz"/> has five).</summary>
        internal const int MaxOffsetSizeDigits = 5;

        /// <summary>
        /// A digit typed on Home's Offset field, added to the size typed so
        /// far: the new buffer, or null when it is refused, which a sixth
        /// digit is (repair 3: it was echoed and then dropped, so Enter set the
        /// first five without a word).
        /// </summary>
        public static string? AppendOffsetSizeDigit(string typedSoFar, char digit)
        {
            if (digit < '0' || digit > '9') return null;
            typedSoFar ??= "";
            return typedSoFar.Length < MaxOffsetSizeDigits ? typedSoFar + digit : null;
        }

        /// <summary>
        /// Set the selected slice's repeater offset direction, and with it the
        /// transmit offset the radio actually acts on (#1288). Off clears the
        /// transmit offset. With <paramref name="typedSizeKHz"/>, a size just
        /// typed in Home's Offset field, the plan starts from THAT size and the
        /// size is stored with the direction ("600 plus" is one setup). Without
        /// one, plus or minus uses the slice's own size, else the band's
        /// customary size (stored on the slice), else the slice is set simplex
        /// and nothing moves. Returns what was set, for the announcement; null
        /// with no slice, a typed size outside 1 to
        /// <see cref="MaxRepeaterOffsetKHz"/>, or no command loop to send it
        /// (repair 2, N-a), when nothing is sent.
        /// </summary>
        /// <remarks>
        /// <para>Planned on the caller's thread so the answer can be spoken at
        /// once, from <see cref="RepeaterStateNow"/>: the slice's state with any
        /// repeater write of ours still waiting in the queue applied, never
        /// FlexLib's cache alone, which changes only when that write runs (the
        /// queue drains then sleeps 25 ms). Planning from the cache was repair
        /// 1's B1: a size typed and then a direction key, two calls
        /// microseconds apart, planned from the old size.</para>
        /// <para>Written through the command queue in ONE item, onto the slice
        /// that was read: size, direction and transmit offset together. The
        /// transmit offset is sent even when FlexLib's cache already holds it
        /// (decision 8): that cache can be stale, because the radio does not
        /// echo a <c>slice set</c> to the client that sent it.</para>
        /// <para>Not gated on the mode (decision 4): outside FM the radio keeps
        /// the transmit offset idle and acts on it again on return to FM
        /// (reading a, 2026-11-24), so an offset set or kept while in another
        /// mode is the repeater setup waiting for FM.</para>
        /// </remarks>
        public RepeaterOffsetOutcome? SetRepeaterOffset(OffsetDirections asked, int? typedSizeKHz = null)
        {
            if (typedSizeKHz is int typed && (typed < 1 || typed > MaxRepeaterOffsetKHz)) return null;
            Slice? slice = theRadio?.ActiveSlice;
            if (slice == null) return null;
            var (_, nowSizeMhz) = RepeaterStateNow(slice);
            int storedKHz = typedSizeKHz ?? StoredSizeKHz(nowSizeMhz);
            var outcome = PlanRepeaterOffset(asked, storedKHz, ValueOf(slice));
            if (typedSizeKHz is int t && outcome.Direction == OffsetDirections.off)
                outcome = new RepeaterOffsetOutcome(OffsetDirections.off, t, false, false);   // the size kept, simplex
            bool storeSize = typedSizeKHz != null || outcome.SizeIsBandDefault;
            double sizeMhz = storeSize ? outcome.SizeKHz / 1000d : nowSizeMhz;
            if (!WriteRepeaterOffset(slice, OffsetDirectionToFlexOffsetDirection(outcome.Direction), sizeMhz, storeSize,
                    SignedTxOffsetMhz(outcome.Direction, outcome.SizeKHz), "repeater offset"))
                return null;
            return outcome;
        }

        /// <summary>
        /// Set the selected slice's repeater offset size in kilohertz, typed in
        /// Home's Offset field and set by Enter (decision 1), and the transmit
        /// offset with it, signed by the direction in force. Returns what was
        /// set; null with no slice, a size outside 1 to
        /// <see cref="MaxRepeaterOffsetKHz"/>, or no command loop to send it,
        /// when nothing is sent.
        /// </summary>
        /// <remarks>The direction is <see cref="RepeaterStateNow"/>'s, so a
        /// direction key still waiting in the queue counts (B1's class).</remarks>
        public RepeaterOffsetOutcome? SetRepeaterOffsetSize(int sizeKHz)
        {
            if (sizeKHz < 1 || sizeKHz > MaxRepeaterOffsetKHz) return null;
            Slice? slice = theRadio?.ActiveSlice;
            if (slice == null) return null;
            var (nowDir, _) = RepeaterStateNow(slice);
            OffsetDirections direction = FlexOffsetDirectionToOffsetDirection(nowDir);
            if (!WriteRepeaterOffset(slice, nowDir, sizeKHz / 1000d, true,
                    SignedTxOffsetMhz(direction, sizeKHz), "repeater offset size"))
                return null;
            return new RepeaterOffsetOutcome(direction, sizeKHz, false, false);
        }

        /// <summary>
        /// What Home says for a repeater offset change (#1288, decision 3):
        /// the direction and the size, never the transmit frequency, the size
        /// in the operator's unit; Terse drops the comma and the unit ("Offset
        /// positive 600"). The words are in the Lexicon (<c>settings.offset.*</c>), approved 2026-12-11.
        /// Pure.
        /// </summary>
        public static string RepeaterOffsetWords(RepeaterOffsetOutcome outcome, RepeaterOffsetUnit unit, VerbosityLevel level)
        {
            if (outcome.SizeNotSet) return Lexicon.Get("settings.offset.size_not_set", level);
            string size = SpokenOffsetSize(outcome.SizeKHz, unit);
            string unitWord = Lexicon.Get(unit == RepeaterOffsetUnit.Megahertz
                ? "settings.offset.unit_megahertz" : "settings.offset.unit_kilohertz");
            if (outcome.Direction == OffsetDirections.off)
                return outcome.SizeKHz > 0
                    ? Lexicon.Get("settings.offset.size_set_simplex", level, ("size", size), ("unit", unitWord))
                    : Lexicon.Get("settings.offset.off", level);
            string direction = Lexicon.Get(outcome.Direction == OffsetDirections.plus
                ? "settings.offset.word_plus" : "settings.offset.word_minus");
            return Lexicon.Get("settings.offset.set", level, ("direction", direction), ("size", size), ("unit", unitWord));
        }

        /// <summary>The size as said: whole kilohertz, or megahertz with up to
        /// three decimals and no trailing zeros ("0.6", "5", "1.25"). Pure.</summary>
        public static string SpokenOffsetSize(int sizeKHz, RepeaterOffsetUnit unit) =>
            unit == RepeaterOffsetUnit.Megahertz
                ? (sizeKHz / 1000m).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                : sizeKHz.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// The marker the shown frequency carries while a repeater offset is
        /// in force (#1288, decision 7 and Noel's notes of 2026-11-24 06:00 and
        /// 06:01): "+" for an offset above, "-" below, "" when none is in
        /// force. Plain text: whether a screen reader speaks it is the
        /// operator's punctuation setting. Pure.
        /// </summary>
        /// <remarks>
        /// "In force" is the radio's own rule (#1207, <see cref="TxOffsetRuleFor"/>):
        /// a transmit offset in FM, or in an FM-like mode nobody has read
        /// (shown rather than hidden, as the lockout judges it); none in a mode
        /// where the radio keeps it idle. Read from <c>TXOffsetFreq</c>, not the
        /// direction: after a reconnect the radio keeps the direction and drops
        /// the transmit offset (2026-11-24, reading 1), and the marker then
        /// tells the truth by going away.
        /// </remarks>
        public static string RepeaterOffsetMark(string? mode, double txOffsetMhz)
        {
            if (TxOffsetRuleFor(mode) == TxOffsetRule.Ignored) return "";
            long hz = TxOffsetHz(txOffsetMhz);
            return hz > 0 ? "+" : hz < 0 ? "-" : "";
        }

        /// <summary>
        /// The marker for the frequency Home and braille show (decision 7): the
        /// transmit slice's while transmitting or showing the transmit
        /// frequency, the selected slice's otherwise, matching
        /// <see cref="TXFrequency"/> and <see cref="VirtualRXFrequency"/>. The
        /// frequency itself is unchanged: still the slice's (the repeater's).
        /// </summary>
        public string ShownFrequencyOffsetMark
        {
            get
            {
                try
                {
                    Slice? s = (Transmit || ShowingXmitFrequency) ? DesignatedTransmitSlice() : SelectedSliceNow();
                    return s == null ? "" : RepeaterOffsetMark(s.DemodMode, s.TXOffsetFreq);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("ShownFrequencyOffsetMark: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                    return "";
                }
            }
        }

        // ---- the slice's repeater state, ours in flight included ----

        /// <summary>What this app knows of one slice's repeater offset: a
        /// write of ours still in the queue and the transmit offset it will
        /// send; a transmit offset sent and not yet answered; corrections
        /// still in the queue; the transmit offset the radio last
        /// acknowledged from us; and the corrections made since (the loop
        /// guard).</summary>
        private sealed class TxOffsetLedger
        {
            internal (FMTXOffsetDirection Dir, double SizeMhz)? Pending;
            internal double PendingTx;
            internal long PendingSeq;
            internal double? InFlight;
            internal long InFlightSeq;
            internal long InFlightTick;
            internal int QueuedCorrections;
            internal double? LastSent;
            internal long CorrectionHz;
            internal int Corrections;
            internal long FirstCorrectionTick;
            internal bool GaveUp;
        }

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Slice, TxOffsetLedger> _txOffsetLedgers = new();
        private long _txOffsetPendingSeq;

        private TxOffsetLedger LedgerFor(Slice slice) => _txOffsetLedgers.GetValue(slice, _ => new TxOffsetLedger());

        /// <summary>
        /// The slice's repeater direction and size as they will be once any
        /// repeater write of ours already queued for it has run; FlexLib's
        /// cached values when none is. Plan from this, never from the cache
        /// alone (repair 1, B1).
        /// </summary>
        private (FMTXOffsetDirection Dir, double SizeMhz) RepeaterStateNow(Slice slice)
        {
            var ledger = LedgerFor(slice);
            lock (ledger)
                return ledger.Pending ?? (slice.RepeaterOffsetDirection, slice.FMRepeaterOffsetFreq);
        }

        /// <summary>One queue item: the size (when <paramref name="storeSize"/>),
        /// the direction and the transmit offset, onto <paramref name="slice"/>;
        /// recorded as pending until it runs, or until the loop closes with it
        /// unrun. False when the queue refused the item (no command loop:
        /// connecting, or the connection ending): then
        /// nothing will be sent, the pending record is withdrawn so the field
        /// reads the radio's own state again, and the caller must not say the
        /// offset was set (repair 2, N-a).</summary>
        private bool WriteRepeaterOffset(Slice slice, FMTXOffsetDirection dir, double sizeMhz, bool storeSize,
            double txOffsetMhz, string what)
        {
            var ledger = LedgerFor(slice);
            long seq = System.Threading.Interlocked.Increment(ref _txOffsetPendingSeq);
            lock (ledger) { ledger.Pending = (dir, sizeMhz); ledger.PendingTx = txOffsetMhz; ledger.PendingSeq = seq; }
            bool queued = q.Enqueue((FunctionDel)(() =>
            {
                try
                {
                    // Repair 3, C3: a slice no longer ours by the time this
                    // runs gets nothing, and no other slice on its index either.
                    string? refused = OffsetSendRefusal(slice, allowUnlisted: false);
                    if (refused != null)
                    {
                        Tracing.TraceLine("RepeaterOffset: " + what + " for slice " + slice.Index + " not sent: " + refused,
                            System.Diagnostics.TraceLevel.Info);
                        return;
                    }
                    if (storeSize) slice.FMRepeaterOffsetFreq = sizeMhz;
                    slice.RepeaterOffsetDirection = dir;
                    SendTxOffset(slice, txOffsetMhz, what);
                }
                finally
                {
                    lock (ledger) if (ledger.PendingSeq == seq) ledger.Pending = null;
                }
            }), what, () =>
            {
                // Accepted, then dropped unrun as the loop closed: the same as a refusal.
                lock (ledger) if (ledger.PendingSeq == seq) ledger.Pending = null;
            });
            if (!queued)
            {
                lock (ledger) if (ledger.PendingSeq == seq) ledger.Pending = null;
                Tracing.TraceLine("RepeaterOffset: " + what + " for slice " + slice.Index
                    + " not sent: the command loop is not running", System.Diagnostics.TraceLevel.Warning);
            }
            return queued;
        }

        /// <summary>
        /// Send the slice's transmit offset, whatever FlexLib's cache holds
        /// (decision 8), as our own command with a reply (repair 3, C2), to a
        /// slice still ours (C3). False when nothing was sent.
        /// </summary>
        /// <remarks>
        /// <para><b>The cache takes the value only when the radio acknowledges
        /// it.</b> FlexLib's <c>TXOffsetFreq</c> setter writes its cache
        /// before the command goes and ignores the answer, so a refused write
        /// left the cache, Home's mark and the transmit rules on a value the
        /// radio never took. Until the answer, the value is in flight, and the
        /// rules judge it (<see cref="PlannedTxOffsetsMhz"/>); acknowledged, it
        /// goes into FlexLib's cache through the slice's own status parser;
        /// refused, the cache keeps the radio's value and the refusal is
        /// traced.</para>
        /// <para><b>Whose slice.</b> As a tune's send does
        /// (<c>WriteTuneTo</c>): a slice that has left our list, or that we are
        /// removing, gets nothing, because a write goes by index and the radio
        /// may already have given that index to another slice. With
        /// <paramref name="allowUnlisted"/>, the recall's deliberate reach, a
        /// slice not yet in our list is accepted when the radio lists it under
        /// our client handle. The window the radio's own removal leaves is the
        /// tune's too: a removal we learn of from status has already happened
        /// at the radio.</para>
        /// </remarks>
        private bool SendTxOffset(Slice slice, double txOffsetMhz, string what, bool allowUnlisted = false)
        {
            string? refused = OffsetSendRefusal(slice, allowUnlisted);
            if (refused != null)
            {
                Tracing.TraceLine("RepeaterOffset: " + what + ": tx_offset_freq for slice " + slice.Index
                    + " not sent: " + refused, System.Diagnostics.TraceLevel.Info);
                return false;
            }
            var ledger = LedgerFor(slice);
            long seq = System.Threading.Interlocked.Increment(ref _txOffsetPendingSeq);
            lock (ledger) { ledger.InFlight = txOffsetMhz; ledger.InFlightSeq = seq; ledger.InFlightTick = Environment.TickCount64; }
            string value = StringHelper.DoubleToString(txOffsetMhz, "f6");
            string? notSent = SendRadioCommandWithReply(slice.Radio ?? theRadio, "slice set " + slice.Index + " tx_offset_freq=" + value,
                reply => TxOffsetAnswered(slice, seq, txOffsetMhz, value, reply));
            if (notSent != null)
            {
                lock (ledger) if (ledger.InFlightSeq == seq) ledger.InFlight = null;
                Tracing.TraceLine("RepeaterOffset: " + what + ": tx_offset_freq for slice " + slice.Index + " not sent: " + notSent,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
            return true;
        }

        /// <summary>The radio's answer to our <c>tx_offset_freq</c> (repair 3, C2).</summary>
        private void TxOffsetAnswered(Slice slice, long seq, double txOffsetMhz, string value,
            Radios.StationConnect.CommandReply reply)
        {
            var ledger = LedgerFor(slice);
            lock (ledger)
            {
                if (ledger.InFlightSeq == seq) ledger.InFlight = null;
                if (reply.Acknowledged) ledger.LastSent = txOffsetMhz;
                else
                {
                    // A value the radio refused is not sent again by a
                    // correction until the direction or size changes, or the
                    // guard's window has passed: the guard is spent on it at once.
                    ledger.CorrectionHz = TxOffsetHz(txOffsetMhz);
                    ledger.Corrections = TxOffsetCorrectionLimit;
                    ledger.FirstCorrectionTick = Environment.TickCount64;
                    ledger.GaveUp = true;
                }
            }
            if (reply.Acknowledged)
            {
                // Into FlexLib's cache as the radio's own report would put it;
                // the change notification that raises reconciles to nothing.
                // Only while the slice is in OUR list (repair 4, F2): a slice in
                // it is ready, so the status parser's trailing CheckReady does
                // nothing, whereas a slice not yet ours (the recall's reach) or
                // already removed could be raised as newly added and put in our
                // list as a phantom. A slice not yet ours takes the value when it
                // arrives: it arrives disagreeing and is corrected like any
                // arrival. A removal CAN fall between the check and the update
                // (our own Slice.Close on the command queue, the loopback
                // release, disconnect cleanup), and that is safe: a slice that
                // was in our list is ready, FlexLib never makes it unready (its
                // only SliceAdded is raised from CheckReady as _ready becomes
                // true, and _ready is never cleared), so the update's trailing
                // CheckReady does nothing and it can raise no phantom; at most
                // it writes a removed object's cache, which nothing reads. The
                // update runs outside our lock, as FlexLib raises slice
                // notifications under no lock of its own.
                bool ours;
                var slices = mySlices;
                if (slices == null) ours = false;
                else lock (slices) ours = slices.Contains(slice);
                if (ours) slice.StatusUpdate("tx_offset_freq=" + value);
                else
                    Tracing.TraceLine("RepeaterOffset: tx_offset_freq=" + value + " acknowledged for slice " + slice.Index
                        + ", which is not in our list; its cache is left to the radio's own status", System.Diagnostics.TraceLevel.Info);
            }
            else
                Tracing.TraceLine("RepeaterOffset: the radio refused tx_offset_freq=" + value + " for slice " + slice.Index
                    + " (" + reply + "); its own value stands, and no correction sends that value again until the slice's"
                    + " direction or size changes, or a report comes more than " + (TxOffsetCorrectionWindowMs / 1000)
                    + " seconds from now; a memory recall still sends its own offset", System.Diagnostics.TraceLevel.Warning);
        }

        /// <summary>How long a <c>tx_offset_freq</c> of ours may go unanswered
        /// before it no longer counts as in flight: a lost answer must not hold
        /// the judge, or the corrections, on it for good.</summary>
        internal const long TxOffsetAnswerWaitMs = 5_000;

        /// <summary>Tests only: the corrections queued for a slice and not yet run or dropped.</summary>
        internal int QueuedOffsetCorrectionsFor(Slice slice)
        {
            var ledger = LedgerFor(slice);
            lock (ledger) return ledger.QueuedCorrections;
        }

        /// <summary>Tests only: age a slice's unanswered <c>tx_offset_freq</c> by
        /// <paramref name="ms"/>, as if that long had passed.</summary>
        internal void AgeTxOffsetInFlightForTests(Slice slice, long ms)
        {
            var ledger = LedgerFor(slice);
            lock (ledger) ledger.InFlightTick -= ms;
        }

        private static bool InFlightNow(TxOffsetLedger ledger) =>
            ledger.InFlight != null && Environment.TickCount64 - ledger.InFlightTick <= TxOffsetAnswerWaitMs;

        /// <summary>
        /// Null when an offset write may go to <paramref name="slice"/> now;
        /// otherwise why not (repair 3, C3). See <see cref="SendTxOffset"/>.
        /// </summary>
        private string? OffsetSendRefusal(Slice slice, bool allowUnlisted)
        {
            var slices = mySlices;
            if (slices == null) return "the slice is gone";
            bool listed;
            lock (slices) listed = slices.Contains(slice);
            if (!listed)
            {
                if (!allowUnlisted) return "the slice is no longer ours";
                List<Slice>? onRadio = slice.Radio?.SliceList;
                bool there = false;
                if (onRadio != null) lock (onRadio) there = onRadio.Contains(slice);
                if (!there || !myClient(slice.ClientHandle)) return "the slice is not ours";
            }
            if (BeingRemovedByUs(slice)) return "the slice is being removed";
            return null;
        }

        /// <summary>
        /// The transmit offset a key queued now would key on (repair 3, C1):
        /// our write still in the queue, else our command sent and not yet
        /// answered, else a queued correction's value when the loop guard would
        /// let it go, else FlexLib's cache. The rules judge a key when it is
        /// admitted and the key then waits in the same queue behind any of
        /// these, so the radio keys on THIS value, not the cache's; the
        /// frequency is judged the same way, a tune still on its way included.
        /// <para><b>A second value (repair 4, F1; repair 5, R4-1):</b> while
        /// our value is unanswered, the slice's direction and size may give
        /// another (another client changed them). A correction then sends that
        /// value whichever order things run in: queued behind our send, it
        /// sends it if it runs after the answer; if it ran before, it returned,
        /// and the answer's own cache write queues one that sends it. So the
        /// derived value is returned as well whenever it differs and the guard
        /// would let it go, whether or not a correction is queued at that
        /// moment. With one client the two agree, since our write sets the
        /// direction and size it sends; the exception is a stored size with
        /// sub-kilohertz precision (another program's; ours are whole
        /// kilohertz), judged as a pair 500 Hz apart or less from our send until
        /// OUR answer arrives: one round trip, never beyond
        /// <see cref="TxOffsetAnswerWaitMs"/>. From the answer on, the derived
        /// value is judged alone, the follow-up correction it queues being
        /// ahead of any key admitted then (repair 6, from Opus's probe P1w).</para>
        /// </summary>
        internal (double Planned, double? AlsoPlanned) PlannedTxOffsetsMhz(Slice slice)
        {
            var ledger = LedgerFor(slice);
            lock (ledger)
            {
                if (ledger.Pending != null) return (ledger.PendingTx, null);
                double derived = DerivedTxOffsetMhz(slice.RepeaterOffsetDirection, slice.FMRepeaterOffsetFreq);
                bool guardLetsGo = !GuardWouldHold(ledger, TxOffsetHz(derived), Environment.TickCount64);
                if (InFlightNow(ledger))
                {
                    double flying = ledger.InFlight!.Value;
                    return guardLetsGo && TxOffsetHz(derived) != TxOffsetHz(flying) ? (flying, derived) : (flying, null);
                }
                if (ledger.QueuedCorrections > 0 && guardLetsGo) return (derived, null);
            }
            return (slice.TXOffsetFreq, null);
        }

        /// <summary>True when the loop guard would leave the slice alone rather
        /// than correct it to <paramref name="derivedHz"/> now. Call under the
        /// ledger's lock.</summary>
        private static bool GuardWouldHold(TxOffsetLedger ledger, long derivedHz, long now) =>
            ledger.CorrectionHz == derivedHz && now - ledger.FirstCorrectionTick <= TxOffsetCorrectionWindowMs
            && ledger.Corrections >= TxOffsetCorrectionLimit;

        /// <summary>
        /// Queue a correction for <paramref name="slices"/>, counted on each
        /// slice until it runs or is dropped, so the transmit rules judge what
        /// it will send (<see cref="PlannedTxOffsetsMhz"/>, repair 3, C1).
        /// </summary>
        private bool QueueOffsetCorrection(Slice[] slices, FunctionDel run, string name)
        {
            foreach (Slice s in slices) { var l = LedgerFor(s); lock (l) l.QueuedCorrections++; }
            void Release()
            {
                foreach (Slice s in slices) { var l = LedgerFor(s); lock (l) if (l.QueuedCorrections > 0) l.QueuedCorrections--; }
            }
            bool queued = q.Enqueue((FunctionDel)(() => { try { run(); } finally { Release(); } }), name, Release);
            if (!queued) Release();
            return queued;
        }

        /// <summary>
        /// The slice's transmit offset as its repeater direction and size say
        /// (decision 5 and decision 8, as SmartSDR's
        /// <c>SliceViewModel.UpdateTXOffsetFreq</c>): plus the size for up,
        /// minus it for down, 0 for simplex. Pure. The size's own sign is
        /// ignored, as the radio stores a size.
        /// </summary>
        public static double DerivedTxOffsetMhz(FMTXOffsetDirection direction, double repeaterOffsetMhz)
        {
            double size = Math.Abs(repeaterOffsetMhz);
            if (double.IsNaN(size) || double.IsInfinity(size)) return 0d;
            return direction switch
            {
                FMTXOffsetDirection.Up => size,
                FMTXOffsetDirection.Down => -size,
                _ => 0d,
            };
        }

        /// <summary>The loop guard: corrections to one value, within this
        /// window, after which a slice is left alone until its direction or
        /// size changes.</summary>
        internal const int TxOffsetCorrectionLimit = 3;
        internal const long TxOffsetCorrectionWindowMs = 5_000;

        /// <summary>
        /// Keep the slice's transmit offset matched to the repeater direction
        /// and size the radio reports (decision 8, Noel 2026-12-11: "make it
        /// similar to smartsdr's default"). Runs on the command queue, after
        /// the whole status line that prompted it has been read.
        /// </summary>
        /// <remarks>
        /// <para><b>As SmartSDR does.</b> Its <c>SliceViewModel</c> calls
        /// <c>UpdateTXOffsetFreq</c> when the radio reports a change to
        /// <c>RepeaterOffsetDirection</c> or <c>FMRepeaterOffsetFreq</c>, and
        /// when it builds a slice's view (decompiled 4.1.x, 55921 to 55925,
        /// 55963 to 55968, 55191 and 55196), in every mode, and never on a
        /// mode change; so this runs on those reports and when a slice of ours
        /// arrives, in every mode, and a mode change sends nothing (decision
        /// 4 stands).</para>
        /// <para><b>Beyond SmartSDR, on purpose:</b> it also runs when the radio
        /// reports a <c>tx_offset_freq</c> that disagrees. During a
        /// <c>memory apply</c> the radio sends status lines carrying the
        /// slice's transmit offset as it stood before (2026-11-24, reading 1),
        /// and it never echoes our own <c>slice set</c> to us; so a stale line
        /// can overwrite FlexLib's cache after our write, and the lockout
        /// would judge a frequency the radio is not transmitting on (repair 1,
        /// B2). The next correction puts the cache and the radio right.</para>
        /// <para>A correction is sent when the cache disagrees with the derived
        /// value, or when what we last sent disagrees; with
        /// <paramref name="force"/>, always. <b>The loop guard:</b> the radio
        /// does not echo our write, so a correction prompts no report; but if
        /// something keeps reporting another value (another client setting it,
        /// a firmware that refuses it), a slice is corrected at most
        /// <see cref="TxOffsetCorrectionLimit"/> times to one value within
        /// <see cref="TxOffsetCorrectionWindowMs"/>, then left alone and
        /// traced, until its direction or size changes.</para>
        /// </remarks>
        internal void ReconcileTxOffset(Slice slice, bool force, string why, bool allowUnlisted = false)
        {
            if (slice == null || theRadio == null) return;
            var ledger = LedgerFor(slice);
            double derived = DerivedTxOffsetMhz(slice.RepeaterOffsetDirection, slice.FMRepeaterOffsetFreq);
            long derivedHz = TxOffsetHz(derived);
            lock (ledger)
            {
                if (ledger.Pending != null) return;   // our own write is on its way, and carries the offset
                if (InFlightNow(ledger)) return;      // sent and not yet answered: the answer decides (repair 3, C2)
                bool cacheAgrees = TxOffsetHz(slice.TXOffsetFreq) == derivedHz;
                bool sentAgrees = ledger.LastSent is not double last || TxOffsetHz(last) == derivedHz;
                if (!force && cacheAgrees && sentAgrees) return;
                if (!force)
                {
                    long now = Environment.TickCount64;
                    if (ledger.CorrectionHz != derivedHz || now - ledger.FirstCorrectionTick > TxOffsetCorrectionWindowMs)
                    {
                        ledger.CorrectionHz = derivedHz;
                        ledger.Corrections = 0;
                        ledger.FirstCorrectionTick = now;
                        ledger.GaveUp = false;
                    }
                    if (ledger.Corrections >= TxOffsetCorrectionLimit)
                    {
                        if (!ledger.GaveUp)
                        {
                            ledger.GaveUp = true;
                            Tracing.TraceLine("ReconcileTxOffset: slice " + slice.Index + " keeps reporting tx_offset_freq "
                                + slice.TXOffsetFreq.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                                + " against " + derived.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                                + "; left alone until its direction or size changes, or a report comes more than "
                                + (TxOffsetCorrectionWindowMs / 1000) + " seconds after the first correction",
                                System.Diagnostics.TraceLevel.Warning);
                        }
                        return;
                    }
                    ledger.Corrections++;
                }
            }
            Tracing.TraceLine("ReconcileTxOffset: slice " + slice.Index + " " + why + ", tx_offset_freq "
                + derived.ToString("F6", System.Globalization.CultureInfo.InvariantCulture), System.Diagnostics.TraceLevel.Info);
            SendTxOffset(slice, derived, why, allowUnlisted);
        }

        /// <summary>True when the slice's reported transmit offset is not the
        /// one its reported direction and size say. Pure over the slice.</summary>
        internal static bool TxOffsetDisagrees(Slice slice) =>
            TxOffsetHz(slice.TXOffsetFreq) != TxOffsetHz(DerivedTxOffsetMhz(slice.RepeaterOffsetDirection, slice.FMRepeaterOffsetFreq));

        /// <summary>
        /// A slice of ours reported a property: on its repeater direction,
        /// size or transmit offset, queue <see cref="ReconcileTxOffset"/>, so
        /// it runs once the whole status line has been read. A change of
        /// direction or size also lifts the loop guard.
        /// </summary>
        internal void OnRepeaterOffsetReported(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (sender is not Slice slice) return;
            switch (e.PropertyName)
            {
                case "RepeaterOffsetDirection":
                case "FMRepeaterOffsetFreq":
                    {
                        var ledger = LedgerFor(slice);
                        lock (ledger) { ledger.Corrections = 0; ledger.GaveUp = false; }
                        QueueReconcileTxOffset(slice, "reported " + e.PropertyName);
                    }
                    break;
                case "TXOffsetFreq":
                    QueueReconcileTxOffset(slice, "reported TXOffsetFreq");
                    break;
            }
        }

        /// <summary>
        /// Queue <see cref="ReconcileTxOffset"/> for a report or an arrival,
        /// once the command loop is running; before it, nothing, because the
        /// queue refuses (and traces an error for) work offered before the
        /// loop, and <see cref="ReconcileTxOffsetsAtLoopOpen"/> covers every
        /// slice of ours the moment the loop opens (repair 2, R1 and N-c).
        /// </summary>
        private void QueueReconcileTxOffset(Slice slice, string why)
        {
            if (!q.MainLoop) return;
            QueueOffsetCorrection(new[] { slice }, () => ReconcileTxOffset(slice, false, why), "repeater offset report");
        }

        /// <summary>
        /// The command loop has just opened on a connect (repair 2, R1): queue
        /// <see cref="ReconcileTxOffset"/> for every slice of ours. Called from
        /// the main thread right after <c>q.MainLoop = true</c>, beside
        /// <c>ApplyPendingMonitorPutBack</c> (#835's pattern), because work
        /// offered earlier is refused: the slices a returning connect restores
        /// arrive, and the station's profile load reports, during the station
        /// phase, before the loop exists, and the radio brings back their
        /// direction and size without <c>tx_offset_freq</c> (2026-11-24,
        /// reading 1). As SmartSDR derives the offset when it builds a slice's
        /// view (decompiled 4.1.x, 55191 and 55196). Each reconcile sends
        /// nothing where the slice already agrees.
        /// </summary>
        internal void ReconcileTxOffsetsAtLoopOpen()
        {
            Slice[] ours;
            lock (mySlices) ours = mySlices.ToArray();
            foreach (Slice s in ours)
            {
                Slice slice = s;
                QueueOffsetCorrection(new[] { slice }, () => ReconcileTxOffset(slice, false, "command loop opened"),
                    "repeater offset at loop open");
            }
        }

        /// <summary>
        /// Recall a memory (#1288, decisions 5 and 8): send "memory apply N",
        /// and once the radio has answered it, bring every slice of ours to the
        /// transmit offset its reported direction and size say; the slice the
        /// memory landed on is sent its offset whatever the cache holds. Runs
        /// where <c>Memory.Select</c> ran before: on the radio queue from the
        /// memory keys, directly from the Memories dialog.
        /// </summary>
        /// <remarks>
        /// <para>On the 8600 (2026-11-24, reading 1), "memory apply" sets the
        /// slice's direction and size and leaves <c>tx_offset_freq</c> alone,
        /// so a repeater memory recalled simplex and a simplex memory recalled
        /// after a repeater one kept the old offset. The status lines the apply
        /// prompts come BEFORE its reply, and each re-derives the offset
        /// (<see cref="OnRepeaterOffsetReported"/>); the reply is the moment the
        /// apply's status has all arrived, so the final word is sent then, not
        /// straight after the apply, where a stale status line could follow
        /// and overwrite it (repair 1, B2).</para>
        /// <para>Sent as FlexLib 4.3.19's <c>Memory.Select</c> sends it, "memory
        /// apply N", with a reply handler. Which slice it lands on: FlexLib sends
        /// no slice, so the radio decides; AetherSDR's source says the ACTIVE
        /// slice (<c>FlexStoredControls.cpp</c> 92 and <c>RadioModel.cpp</c>
        /// 10233), and SmartSDR's Memories window calls <c>Select</c> with no
        /// slice either. Not read off a radio with two slices. So the active
        /// slice is sent its offset outright, and every other slice of ours is
        /// reconciled too, which sends nothing where its report agrees.</para>
        /// </remarks>
        /// <returns>True when the recall was handed to the radio (or, with no
        /// radio of ours, to FlexLib's own select); false when it was refused or
        /// never written (#1444, repair round fourteen: the hold at the bytes can
        /// refuse it after every question before), so the caller promises no
        /// landing for it.</returns>
        public bool RecallMemory(Memory memory)
        {
            if (memory == null) return false;
            var radio = theRadio;
            if (radio == null) { memory.Select(); return true; }
            // While an Audio Check holds the transmitter (#1444, repair round
            // nine, Codex's twelfth recheck, blocking 4) a recall is refused: it
            // can move the transmit slice to another band, and a band change
            // recalls that band's power. Asked here, said with the check's
            // sentence when the recall is the operator's; and again as it is
            // sent, through the noticed send, so no route can bypass it.
            if (RefusedWhileCheckHolds("memory-recall", CheckPowerClaim.PowerRoute.MemoryRecall)) return false;
            return SendReplyCommandNoticed(radio, (seq, resp, s) =>
            {
                // Counted on the slices it will reach, so a key admitted
                // before it runs is judged on what it sends (repair 3, C1).
                Slice? active = theRadio?.ActiveSlice;
                Slice[] reach;
                lock (mySlices) reach = mySlices.ToArray();
                if (active != null && Array.IndexOf(reach, active) < 0 && myClient(active.ClientHandle)) reach = reach.Append(active).ToArray();
                QueueOffsetCorrection(reach, () => ReconcileAfterRecall(memory.Index, resp == 0), "memory recall offset");
            }, "memory apply " + memory.Index, "memory recall") != 0;
        }

        private void ReconcileAfterRecall(int memoryIndex, bool applied)
        {
            Slice? active = theRadio?.ActiveSlice;
            if (!applied)
                Tracing.TraceLine("RecallMemory: memory " + memoryIndex + " was refused; offsets reconciled from the radio's report only",
                    System.Diagnostics.TraceLevel.Warning);
            Slice[] ours;
            lock (mySlices) ours = mySlices.ToArray();
            foreach (Slice s in ours)
                ReconcileTxOffset(s, force: applied && ReferenceEquals(s, active), "memory " + memoryIndex + " recalled");
            if (active != null && Array.IndexOf(ours, active) < 0)
                // The recall's deliberate reach: the slice it landed on, ours on
                // the radio but not yet in our list (repair 3 keeps it, C3).
                ReconcileTxOffset(active, force: applied, "memory " + memoryIndex + " recalled", allowUnlisted: true);
        }
    }
}
