#nullable enable
using System;
using Flex.Smoothlake.FlexLib;
using JJTrace;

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

        /// <summary>
        /// Set the selected slice's repeater offset direction, and with it the
        /// transmit offset the radio actually acts on (#1288). Off clears the
        /// transmit offset. Plus or minus with no size of the slice's own uses
        /// the band's customary size and stores it on the slice; with no
        /// customary size either, the slice is set simplex and nothing moves.
        /// Returns what was set, for the announcement; null with no slice.
        /// </summary>
        /// <remarks>
        /// Read on the caller's thread, from FlexLib's cached slice values, so
        /// the answer can be spoken at once; written through the command queue
        /// in one item, onto the slice that was read, so the three writes go
        /// out together and to that slice even if another is selected before
        /// the queue runs. FlexLib's setters skip a value equal to what the
        /// slice already holds, so nothing redundant is sent.
        /// <para>Not gated on the mode (decision 4): outside FM the radio keeps
        /// the transmit offset idle and acts on it again on return to FM
        /// (reading a, 2026-11-24), so an offset set or kept while in another
        /// mode is the repeater setup waiting for FM.</para>
        /// </remarks>
        public RepeaterOffsetOutcome? SetRepeaterOffset(OffsetDirections asked)
        {
            Slice? slice = theRadio?.ActiveSlice;
            if (slice == null) return null;
            var outcome = PlanRepeaterOffset(asked, StoredSizeKHz(slice.FMRepeaterOffsetFreq), ValueOf(slice));
            FMTXOffsetDirection dir = OffsetDirectionToFlexOffsetDirection(outcome.Direction);
            double txOffset = SignedTxOffsetMhz(outcome.Direction, outcome.SizeKHz);
            bool storeSize = outcome.SizeIsBandDefault;
            double sizeMhz = outcome.SizeKHz / 1000d;
            q.Enqueue((FunctionDel)(() =>
            {
                if (storeSize) slice.FMRepeaterOffsetFreq = sizeMhz;
                slice.RepeaterOffsetDirection = dir;
                slice.TXOffsetFreq = txOffset;
            }), "repeater offset");
            return outcome;
        }

        /// <summary>
        /// Set the selected slice's repeater offset size in kilohertz, typed in
        /// Home's Offset field (decision 1), and the transmit offset with it
        /// when a direction is set. Returns what was set; null with no slice or
        /// a size outside 1 to <see cref="MaxRepeaterOffsetKHz"/>, when nothing
        /// is sent.
        /// </summary>
        public RepeaterOffsetOutcome? SetRepeaterOffsetSize(int sizeKHz)
        {
            if (sizeKHz < 1 || sizeKHz > MaxRepeaterOffsetKHz) return null;
            Slice? slice = theRadio?.ActiveSlice;
            if (slice == null) return null;
            OffsetDirections direction = FlexOffsetDirectionToOffsetDirection(slice.RepeaterOffsetDirection);
            double txOffset = SignedTxOffsetMhz(direction, sizeKHz);
            double sizeMhz = sizeKHz / 1000d;
            q.Enqueue((FunctionDel)(() =>
            {
                slice.FMRepeaterOffsetFreq = sizeMhz;
                slice.TXOffsetFreq = txOffset;
            }), "repeater offset size");
            return new RepeaterOffsetOutcome(direction, sizeKHz, false, false);
        }

        /// <summary>
        /// What Home says for a repeater offset change (#1288, decision 3):
        /// the direction and the size, never the transmit frequency, the size
        /// in the operator's unit; Terse drops the comma and the unit ("Offset
        /// positive 600"). DRAFT words in the Lexicon (<c>settings.offset.*</c>).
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

        /// <summary>
        /// The transmit offset a recalled memory means (#1288, decision 5):
        /// its stored size, signed by its stored direction; 0 for simplex.
        /// Pure. The size's own sign is ignored, as the radio stores a size.
        /// </summary>
        public static double MemoryTxOffsetMhz(FMTXOffsetDirection direction, double repeaterOffsetMhz)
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

        /// <summary>
        /// Recall a memory, and then set the transmit offset from the memory's
        /// own direction and size, or clear it for a simplex memory (#1288,
        /// decision 5). Runs where <c>Memory.Select</c> ran before: on the radio
        /// queue from the memory keys, directly from the Memories dialog.
        /// </summary>
        /// <remarks>
        /// <para>On the 8600 (2026-11-24, readings 2 and 3), "memory apply" sets
        /// the slice's stored direction and size and leaves tx_offset_freq
        /// alone: a repeater memory recalled simplex on the air, and a simplex
        /// memory recalled after a repeater one kept the old offset and
        /// transmitted on the wrong frequency. FlexLib 4.3.19's
        /// <c>Memory.Select</c> sends the same "memory apply N"; whether newer
        /// firmware also sets the offset is not known on this machine, and this
        /// step is harmless if it does: the same value is set twice.</para>
        /// <para>The memory lands on the radio's active slice (reading 5), so
        /// the offset goes to that slice. Commands reach the radio in order, so
        /// the offset follows the apply.</para>
        /// </remarks>
        public void RecallMemory(Memory memory)
        {
            if (memory == null) return;
            memory.Select();
            Slice? slice = theRadio?.ActiveSlice;
            if (slice == null)
            {
                Tracing.TraceLine("RecallMemory: no active slice; memory " + memory.Index + " recalled, offset not set",
                    System.Diagnostics.TraceLevel.Warning);
                return;
            }
            slice.TXOffsetFreq = MemoryTxOffsetMhz(memory.OffsetDirection, memory.RepeaterOffset);
        }
    }
}
