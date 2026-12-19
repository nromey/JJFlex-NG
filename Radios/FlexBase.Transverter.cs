#define CWMonitor
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// FlexBase, transverter (XVTR) power.
    /// </summary>
    /// <remarks>
    /// Moved unchanged from FlexBase.cs on 2026-10-19 by the Barefoot Balun split
    /// (branch refactor/flexbase-partials): whole regions, no member edited.
    /// </remarks>
    public partial class FlexBase
    {
        #region Transverter (XVTR) Power — QB Track I

        // Transverter definitions reported by the radio ("sub xvtr all" is part
        // of the FlexLib connect sequence, so XvtrAdded/XvtrRemoved fire without
        // any extra subscription). Radio._xvtrs is private with no public list
        // accessor, so we mirror it here via the public events.
        private readonly List<Xvtr> myXvtrs = new List<Xvtr>();

        private void xvtrAdded(Xvtr xvtr)
        {
            lock (myXvtrs)
            {
                if (!myXvtrs.Contains(xvtr)) myXvtrs.Add(xvtr);
            }
            Tracing.TraceLine($"xvtrAdded: index={xvtr.Index} name={xvtr.Name} rf={xvtr.RFFreq}", TraceLevel.Info);
        }

        private void xvtrRemoved(Xvtr xvtr)
        {
            lock (myXvtrs)
            {
                myXvtrs.Remove(xvtr);
            }
            Tracing.TraceLine($"xvtrRemoved: index={xvtr.Index} name={xvtr.Name}", TraceLevel.Info);
        }

        /// <summary>
        /// True when the transmit slice's TX antenna is the transverter port.
        /// Power surfaces switch from watts to dBm drive in this state — mixer
        /// overdrive is the classic transverter killer, and the radio's own
        /// design puts fine drive control (hundredths of a dB) only here.
        /// </summary>
        public bool TXAntennaIsTransverter =>
            string.Equals(TXAntennaName, "XVTR", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The transverter definition covering the transmit slice's frequency
        /// (the selected slice's when nothing transmits — see
        /// <see cref="SliceForTransmitSetting()"/>), or null. It is the transmit
        /// slice's band that the drive in dBm goes to, so it must be the
        /// transmit slice's frequency that names the band.
        /// Selection: among valid XVTRs whose RF start frequency is at or
        /// below the slice frequency, the highest start wins (an XVTR band has a
        /// start but no reported width). Falls back to the only defined XVTR
        /// when exactly one exists.
        /// </summary>
        public Xvtr ActiveXvtr
        {
            get
            {
                // The slice's ONE value (#642, repair round 6), the number F
                // names: a band change still on its way is the band the drive
                // goes to. FlexLib's own number is only what the radio last
                // reported, so after a band change is sent it still names the
                // old band, and drive set then went to the old band's
                // definition. The drive's own queued write runs after the tune's.
                Slice txSlice = SliceForTransmitSetting();
                double freqMHz = txSlice == null ? 0.0 : LongFreqToLibFreq(ValueOf(txSlice));
                lock (myXvtrs)
                {
                    if (myXvtrs.Count == 0) return null;
                    Xvtr best = null;
                    foreach (var x in myXvtrs)
                    {
                        if (!x.Valid) continue;
                        if (x.RFFreq > freqMHz + 0.000001) continue;
                        if (best == null || x.RFFreq > best.RFFreq) best = x;
                    }
                    if (best != null) return best;
                    // No band match — a single defined XVTR is unambiguous.
                    return (myXvtrs.Count == 1) ? myXvtrs[0] : null;
                }
            }
        }

        /// <summary>True when the TX antenna is the XVTR port AND we can resolve which transverter it drives.</summary>
        public bool XvtrPowerAvailable => TXAntennaIsTransverter && ActiveXvtr != null;

        /// <summary>Name of the active transverter definition ("2M", "70CM"...), empty if none.</summary>
        public string ActiveXvtrName => ActiveXvtr?.Name ?? string.Empty;

        // Drive is carried in hundredths of a dBm (centi-dBm) so integer-based
        // UI controls can adjust it; Xvtr.MaxPower itself is a double in dBm.
        public const int XvtrDriveMinCentiDbm = -1000;         // -10.00 dBm, FlexLib floor
        public const int XvtrDriveIncrementCentiDbm = 10;      // 0.10 dB per step

        /// <summary>
        /// Upper drive limit in centi-dBm, mirroring the FlexLib Xvtr.MaxPower
        /// clamp: IF below 80 MHz allows +10 dBm on 6400/6600 (else +15);
        /// IF at or above 80 MHz allows +8 dBm. The vendor setter clamps
        /// again, so this is a UI bound, not the enforcement point.
        /// </summary>
        public int XvtrDriveMaxCentiDbm
        {
            get
            {
                var x = ActiveXvtr;
                if (x == null) return 1000;
                string model = theRadio?.Model ?? string.Empty;
                double limit;
                if (x.IFFreq < 80.0)
                {
                    limit = (model == "FLEX-6400M" || model == "FLEX-6400"
                          || model == "FLEX-6600M" || model == "FLEX-6600") ? 10.0 : 15.0;
                }
                else
                {
                    limit = 8.0;
                }
                return (int)Math.Round(limit * 100.0);
            }
        }

        /// <summary>
        /// Transverter drive power in centi-dBm (e.g. 550 = 5.50 dBm). Reads and
        /// writes the active transverter's MaxPower. No-op when no transverter
        /// is resolvable.
        /// </summary>
        public int XvtrDrivePowerCentiDbm
        {
            get
            {
                var x = ActiveXvtr;
                return (x == null) ? 0 : (int)Math.Round(x.MaxPower * 100.0);
            }
            set
            {
                var x = ActiveXvtr;
                if (x == null) return;
                double dbm = value / 100.0;
                // A drive change is refused at the ask while an Audio Check holds
                // the transmitter (#1444, repair round eight), and again as it is
                // sent, below. With its direction (repair round nine): a drive at
                // or under the one in force on this transverter goes.
                if (RefusedWhileCheckHolds("transverter-drive", CheckPowerClaim.PowerRoute.TransverterDriveTo(x.Index, dbm))) return;
                q.Enqueue((FunctionDel)(() =>
                {
                    // A power route (#1444, repairs three and four): a drive change
                    // is a power change, seen as it is sent, on a typed route
                    // (until repair four this notice lacked the "=", so it was
                    // classified as no power route at all and broke nothing).
                    if (CheckPowerClaim.TransverterDriveGoingOut(theRadio, x.Index, dbm, "the transverter drive setter") != null) return;
                    WriteTransverterDrive(theRadio, x, dbm, "the transverter drive setter");
                }), "XvtrDrive");
            }
        }

        /// <summary>
        /// Write transverter <paramref name="x"/>'s drive, <paramref name="dbm"/>
        /// clamped as FlexLib's <c>Xvtr.MaxPower</c> setter clamps it, on a road
        /// whose bytes and outcome this app sees (#1444, repair round twelve,
        /// Codex's fifteenth recheck, blocking 1). Every drive write of ours that
        /// is not raw already comes through here.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why not FlexLib's setter.</b> Round eleven called the setter and
        /// recorded only when <c>MaxPower</c> read differently before and after
        /// it. Those are two cache reads, not the write: the setter caches, sends,
        /// then returns, and the radio's status updates the same cache on the
        /// reader. Codex delivered an older +5 report while the setter's
        /// <c>xvtr set 0 max_power=-5.00</c> was at the transport, so before and
        /// after both read +5, the lowering on the wire was never recorded, and a
        /// +3 went out under a check's hold: possibly 8 dB up.
        /// </para>
        /// <para>
        /// <b>What is sent instead.</b> The setter's own line, built here with its
        /// clamp and its format (<see cref="ClampedTransverterDrive"/>,
        /// <see cref="CheckPowerClaim.PowerRoute.TransverterDriveCommand"/>), through
        /// <see cref="SendReplyCommandRecorded(Radio, ReplyHandler, string, string, out bool)"/>:
        /// the value recorded is the value written, kept only when the write pin
        /// says it was written, and resolved by its own reply. It is always sent,
        /// where the setter sent nothing when the clamped value equalled its cache
        /// (a cache an older report can have put back is no reason to skip a write).
        /// </para>
        /// <para>
        /// <b>FlexLib's cache follows the radio's acknowledged word, never the
        /// setter</b> (repair round thirteen, Codex's sixteenth recheck,
        /// blocking 1). After this drive's reply, accepted or refused, and after
        /// its withdrawal, the cache is moved to the radio's last word in the
        /// book the drive was recorded on, whatever else is still pending
        /// (<see cref="FollowDriveCache"/>), the way FlexLib's own status parser
        /// moves it (<c>Xvtr.StatusUpdate</c>, public; it sends nothing). Round
        /// twelve moved it only when the acceptance was the last word with
        /// nothing pending, so an accepted +5 followed by a refused +7 left it at
        /// the old value for good: Home and the Power dialog read 0, and under a
        /// hold a genuine lowering to +3 was refused against that stale 0. What
        /// is still pending bounds the hold in the book, never through the cache.
        /// </para>
        /// </remarks>
        private static void WriteTransverterDrive(Radio radio, Xvtr x, double dbm, string road)
        {
            if (radio == null || x == null) return;
            double value = ClampedTransverterDrive(radio, x, dbm);
            string command = CheckPowerClaim.PowerRoute.TransverterDriveCommand(x.Index, value);
            SendReplyCommandRecorded(radio, (_, _, _) => { }, command, road, out bool written, x);
            if (!written)
                Tracing.TraceLine("Transverter drive: '" + command + "' (" + road + ") was not proven written: see the drive evidence's own line",
                    TraceLevel.Warning);
        }

        /// <summary>
        /// Move transverter <paramref name="x"/>'s FlexLib cache to the radio's
        /// last word on transverter <paramref name="index"/> in
        /// <paramref name="connection"/>'s drive book, when they differ (#1444,
        /// repair round thirteen). Called by the recorded send after each change
        /// a typed drive makes to that book: its reply, accepted or refused, and
        /// its withdrawal.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Only while <paramref name="connection"/> is still the radio's own: a
        /// late reply from a connection that has since been replaced belongs to
        /// a book nothing reads any more, and the new connection's reports own
        /// the cache. Nothing is moved before the radio has a word on this
        /// connection (a status, or a drive of ours it accepted).
        /// </para>
        /// <para>
        /// A reply runs on the reader's thread, in order with the radio's
        /// statuses, so the cache and the book cannot pass each other there. A
        /// withdrawal runs on the sending thread; it never changes the last word,
        /// so it moves the cache only when something else left the two apart.
        /// </para>
        /// </remarks>
        private static void FollowDriveCache(Radio radio, CommandConnection connection, Xvtr x, int index)
        {
            if (radio == null || connection == null || x == null) return;
            // Under the transport's ConnectionSync (#1444, repair round fourteen,
            // Codex's seventeenth recheck): FlexLib parses a status under it, and
            // the app's evidence hears that same status under it, so here the
            // cache and the book are read and moved between statuses, never
            // between FlexLib's move of the cache and the book's. Bounded: a
            // status still being parsed is let finish, and this move is skipped,
            // since that status puts the cache and the book on its own word.
            object sync = InterlockReports.ConnectionSyncOf(radio);
            bool taken = false;
            try
            {
                if (sync != null)
                {
                    System.Threading.Monitor.TryEnter(sync, Flex.Smoothlake.FlexLib.CommandWritePin.SerializeBound, ref taken);
                    if (!taken)
                    {
                        Tracing.TraceLine("Transverter drive: the cache was not moved to the book's word (a status was being parsed)", TraceLevel.Info);
                        return;
                    }
                }
                if (!ReferenceEquals(radio.CurrentCommandConnection, connection)) return;
                if (TransverterDriveEvidence.On(connection).Of(index).LastWord is not double word) return;
                if (Math.Abs(x.MaxPower - word) < 0.005) return;
                x.StatusUpdate("max_power=" + word.ToString("f2", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("Transverter drive: moving FlexLib's cache to the radio's word threw: " + ex.Message, TraceLevel.Error);
            }
            finally
            {
                if (taken) System.Threading.Monitor.Exit(sync);
            }
        }

        /// <summary>
        /// <paramref name="dbm"/> clamped exactly as FlexLib's <c>Xvtr.MaxPower</c>
        /// setter clamps it (FlexLib 4.2.20, <c>Xvtr.cs</c>): with an IF below
        /// 80 MHz at most +10 dBm on a 6400 or 6600 (M or not) and +15 dBm on
        /// any other model, with an IF at or above 80 MHz at most +8 dBm; and
        /// never below -10 dBm.
        /// </summary>
        internal static double ClampedTransverterDrive(Radio radio, Xvtr x, double dbm)
        {
            double value = dbm;
            if (x.IFFreq < 80.0)
            {
                string model = radio?.Model ?? string.Empty;
                double max = model == "FLEX-6400M" || model == "FLEX-6400" || model == "FLEX-6600M" || model == "FLEX-6600" ? 10.0 : 15.0;
                if (value > max) value = max;
            }
            else if (value > 8.0) value = 8.0;
            if (value < -10.0) value = -10.0;
            return value;
        }

        #endregion
    }
}
