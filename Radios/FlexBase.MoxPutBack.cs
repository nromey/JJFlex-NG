#nullable enable
using System;
using System.Diagnostics;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// FlexBase, putting FlexLib's Mox cache back after an ordinary key whose
    /// bytes were refused (#1444, repair round ten, Codex's thirteenth recheck,
    /// blocking 4b).
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> FlexLib's Mox setter caches Mox on and announces it
    /// BEFORE its <c>xmit 1</c> reaches the transport. When a check's claim opens
    /// while that key waits at the write gate, the bytes are refused, and round
    /// nine put the cache back through the same setter. But a radio report parsed
    /// while the key waited is NEWER than our write: a TRANSMITTING from a
    /// hardware line (<c>source=RCA</c>) left the cache reading on, which was the
    /// radio's word, and the put-back overwrote it to off, and then tried to send
    /// an <c>xmit 0</c> as well.</para>
    /// <para><b>The rule.</b> The same one FlexLib's own forced writes keep
    /// (MIGRATION.md item 22, <c>SendCommandForced</c>): the count of FlexLib's
    /// Mox reports is read before the setter, and the cache is changed only
    /// under FlexLib's report lock. If no report of our Mox arrived since, the
    /// cache goes back to off, which is what it read before our write. If one
    /// did, the cache becomes what that report says (FlexLib's own rule for it),
    /// so a TRANSMITTING stays on and a receive report the setter skipped as
    /// unchanged still reads off. No command is sent: the key's bytes never
    /// reached the radio, so there is nothing of ours to unkey.</para>
    /// <para><b>Reflection.</b> FlexLib keeps the count, the lock and the cache
    /// private, and this round may not patch the vendor tree. The names are
    /// pinned by a test (<c>MoxPutBackTests</c>); if any is ever missing the
    /// cache is left as it is and the trace says so, which reads Mox on rather
    /// than off: the side that unkeys at the next release.</para>
    /// </remarks>
    public partial class FlexBase
    {
        private const BindingFlags MoxPrivates = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo? s_moxReportsField = typeof(Radio).GetField("_moxReports", MoxPrivates);
        private static readonly FieldInfo? s_reportedCacheSyncField = typeof(Radio).GetField("_reportedCacheSync", MoxPrivates);
        private static readonly FieldInfo? s_moxField = typeof(Radio).GetField("_mox", MoxPrivates);
        private static readonly FieldInfo? s_interlockStateField = typeof(Radio).GetField("_interlockState", MoxPrivates);
        private static readonly FieldInfo? s_txClientHandleField = typeof(Radio).GetField("_txClientHandle", MoxPrivates);
        private static readonly MethodInfo? s_isInterlockMox = typeof(Radio).GetMethod("IsInterlockMox", MoxPrivates);
        private static readonly MethodInfo? s_shouldUpdateMox = typeof(Radio).GetMethod("ShouldUpdateMoxOrTuneState", MoxPrivates);
        private static readonly MethodInfo? s_raisePropertyChanged =
            typeof(Radio).GetMethod("RaisePropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new[] { typeof(string) }, null);

        /// <summary>True when every FlexLib private the put-back reads is present (pinned by a test).</summary>
        internal static bool MoxPutBackReady =>
            s_moxReportsField != null && s_reportedCacheSyncField != null && s_moxField != null
            && s_interlockStateField != null && s_txClientHandleField != null
            && s_isInterlockMox != null && s_shouldUpdateMox != null && s_raisePropertyChanged != null;

        /// <summary>
        /// FlexLib's count of Mox reports on <paramref name="radio"/>, read under
        /// its report lock; -1 when it cannot be read. Read just before an
        /// ordinary key's setter, for <see cref="PutMoxCacheBack"/>.
        /// </summary>
        internal static long MoxReportsOf(Radio radio)
        {
            if (!MoxPutBackReady) return -1;
            try
            {
                lock (s_reportedCacheSyncField!.GetValue(radio)!) return (long)s_moxReportsField!.GetValue(radio)!;
            }
            catch { return -1; }
        }

        /// <summary>
        /// Put FlexLib's Mox cache back after an ordinary key of ours that was
        /// cached on and never written (see the remarks on this part). Off, when
        /// no report of our Mox arrived since <paramref name="reportsBefore"/>;
        /// otherwise the newest report's own word. No command is sent. Returns
        /// what was done, for the trace.
        /// </summary>
        internal static string PutMoxCacheBack(Radio radio, long reportsBefore)
        {
            if (reportsBefore < 0 || !MoxPutBackReady)
                return "FlexLib's Mox cache was left as it was (its report count could not be read)";
            bool changed = false;
            string done;
            try
            {
                lock (s_reportedCacheSyncField!.GetValue(radio)!)
                {
                    bool cached = (bool)s_moxField!.GetValue(radio)!;
                    long now = (long)s_moxReportsField!.GetValue(radio)!;
                    bool target;
                    if (now == reportsBefore)
                    {
                        target = false;
                        done = "FlexLib's Mox cache was put back to off";
                    }
                    else
                    {
                        // The radio spoke about our Mox while the key waited:
                        // its word, by FlexLib's own rule for a report.
                        var state = s_interlockStateField!.GetValue(radio)!;
                        var handle = s_txClientHandleField!.GetValue(radio)!;
                        target = (bool)s_isInterlockMox!.Invoke(radio, new[] { state })!
                            && (bool)s_shouldUpdateMox!.Invoke(radio, new[] { handle })!;
                        done = "a newer radio report (" + state + ") stands: FlexLib's Mox cache reads " + (target ? "on" : "off");
                    }
                    if (cached != target)
                    {
                        s_moxField.SetValue(radio, target);
                        changed = true;
                    }
                }
            }
            catch (Exception ex)
            {
                return "FlexLib's Mox cache was left as it was (" + ex.GetType().Name + ")";
            }
            if (changed)
            {
                try { s_raisePropertyChanged!.Invoke(radio, new object[] { nameof(Radio.Mox) }); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TransmitWork: announcing FlexLib's Mox put-back threw: " + ex.Message, TraceLevel.Error);
                }
            }
            return done;
        }
    }
}
