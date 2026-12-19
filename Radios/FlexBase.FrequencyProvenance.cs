#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// FlexBase, where a slice's frequency came from (#1429, the steps 6 to 8
    /// repair round 2, repair 2; reworked in repair round 3, repair 1).
    /// </summary>
    /// <remarks>
    /// <para>A JJ key layer's Escape may put back only a frequency the layer is
    /// still responsible for. A number is not an origin: after two steps,
    /// another client stepping back to the first step's number looked like the
    /// layer's own work (repair round 2). So each request of ours is an object
    /// with a fate (<see cref="TuneRequest"/>), settled only by its own
    /// sequence-bearing reply, where every answer already arrives
    /// (<c>AnswerTune</c>).</para>
    /// <para><b>A frequency status is never our own receipt (repair round 3,
    /// the layers recheck's blocker 1).</b> Round 2 took a status equal to a
    /// request of ours still outstanding as that request's echo. The radio does
    /// the opposite: measured on a FLEX-8600 on 2026-11-06, over SmartLink and
    /// on LAN, it sends a slice's new <c>rf_frequency</c> to every OTHER client
    /// and only the sequence-bearing reply to the client that tuned
    /// (MIGRATION.md item 26; <see cref="FrequencyEchoGuard"/>'s remarks;
    /// <c>TuneReplied</c>). So every status that moves the slice is a move from
    /// elsewhere, whatever its number: another client, the radio's knob, or a
    /// change the radio made itself. It is heard on FlexLib's
    /// <c>Slice.FrequencyReported</c> (MIGRATION.md item 23), which carries
    /// every status arrival and never our own publication of a reply, rather
    /// than the changed-only <c>Freq</c> notification, which our replies and
    /// reconciles raise too.</para>
    /// <para><b>Builder's choice (repair round 3):</b> a status equal to the
    /// frequency already standing in FlexLib's cache did not move the slice, so
    /// it is not counted. The radio repeats a slice's frequency in status lines
    /// about something else, and putting back over a frequency nobody moved
    /// overwrites nothing.</para>
    /// <para><b>Scope.</b> Everything here is per slice OBJECT, and a mark
    /// (<see cref="FrequencyProvenanceMark"/>) is per layer visit and carries
    /// the connection falls counted, so an earlier visit's requests and an
    /// earlier connection's never vouch for anything in a newer one. A request
    /// dropped from the bounded table, or outstanding when its slice is removed
    /// or the connection falls, is settled <see cref="RequestFate.Unknown"/>:
    /// its reply will never be matched, so it never qualifies for a put-back,
    /// and a late reply cannot leave it Pending for ever. No clock is
    /// consulted: the order of replies and reports decides.</para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>What became of one of our tune requests.</summary>
        public enum RequestFate
        {
            /// <summary>Asked for, not answered yet.</summary>
            Pending,
            /// <summary>The radio acknowledged it, by its own reply.</summary>
            Accepted,
            /// <summary>Refused, here or by the radio: it never moved the slice.</summary>
            Refused,
            /// <summary>
            /// Its own reply can no longer be matched (repair round 3): dropped
            /// from the slice's bounded table, or its slice removed or its
            /// connection fallen while it was outstanding. Nobody can say
            /// whether the radio took it.
            /// </summary>
            Unknown,
        }

        /// <summary>
        /// One tune request of ours, by identity: the slice it was made on,
        /// its request id there, the frequency asked for, and its fate.
        /// </summary>
        public sealed class TuneRequest
        {
            private int _fate = (int)RequestFate.Pending;

            internal TuneRequest(Slice slice, long id, ulong hz, long serial)
            {
                Slice = slice;
                Id = id;
                Hz = hz;
                Serial = serial;
            }

            internal Slice Slice { get; }
            internal long Id { get; }

            /// <summary>Its place among every request made on its slice, from 1.</summary>
            internal long Serial { get; }

            /// <summary>The frequency asked for, in hertz.</summary>
            public ulong Hz { get; }

            /// <summary>What became of it so far.</summary>
            public RequestFate Fate => (RequestFate)Volatile.Read(ref _fate);

            /// <summary>The first final answer wins; a pending request only ever settles once.</summary>
            internal void Settle(RequestFate fate) =>
                Interlocked.CompareExchange(ref _fate, (int)fate, (int)RequestFate.Pending);

            /// <inheritdoc/>
            public override string ToString() => "request " + Id + " to " + Hz + " (" + Fate + ")";
        }

        /// <summary>
        /// One slice's provenance: the status reports that moved it, every
        /// request of ours made on it, and those still outstanding.
        /// </summary>
        private sealed class SliceOrigin
        {
            public long FromElsewhere;
            public long Made;
            public readonly Dictionary<long, TuneRequest> Outstanding = new();
        }

        /// <summary>
        /// How many unanswered requests a slice remembers. A request whose
        /// answer never comes is dropped oldest first, settled Unknown.
        /// </summary>
        internal const int OutstandingRequestsKept = 64;

        private readonly ConditionalWeakTable<Slice, SliceOrigin> _origins = new();

        private SliceOrigin OriginOf(Slice slice) => _origins.GetValue(slice, _ => new SliceOrigin());

        /// <summary>The calling thread's last admitted request, set by <c>RequestTune</c>.</summary>
        [System.ThreadStatic] private static TuneRequest? t_lastRequest;

        /// <summary>
        /// The request the calling thread's last frequency set made, when
        /// <see cref="TuneAdmittedHere"/> is true; read it right after the set.
        /// Null when the set was refused before any request was made.
        /// </summary>
        public TuneRequest? LastTuneRequestHere => t_lastRequest;

        /// <summary>A new request of ours on <paramref name="slice"/>, outstanding until it is answered.</summary>
        private TuneRequest NoteRequestMade(Slice slice, long id, ulong hz)
        {
            var origin = OriginOf(slice);
            TuneRequest request;
            TuneRequest? dropped = null;
            lock (origin)
            {
                request = new TuneRequest(slice, id, hz, ++origin.Made);
                origin.Outstanding[id] = request;
                if (origin.Outstanding.Count > OutstandingRequestsKept)
                {
                    long oldest = long.MaxValue;
                    foreach (long k in origin.Outstanding.Keys) if (k < oldest) oldest = k;
                    origin.Outstanding.Remove(oldest, out dropped);
                }
            }
            // Its reply can no longer be matched to it (repair round 3).
            dropped?.Settle(RequestFate.Unknown);
            return request;
        }

        /// <summary>Request <paramref name="id"/> on <paramref name="slice"/> has its final answer, by its own reply.</summary>
        private void SettleRequest(Slice slice, long id, RequestFate fate)
        {
            var origin = OriginOf(slice);
            TuneRequest? request;
            lock (origin)
            {
                if (!origin.Outstanding.TryGetValue(id, out request)) return;
                origin.Outstanding.Remove(id);
            }
            request.Settle(fate);
        }

        /// <summary>
        /// Every request still outstanding on <paramref name="slice"/>, or on
        /// every slice when it is null (the connection fell), is settled
        /// Unknown: its reply will not come on this connection (repair round 3).
        /// </summary>
        private void ForgetOutstandingRequests(Slice? slice)
        {
            var origins = new List<SliceOrigin>();
            if (slice != null)
            {
                if (_origins.TryGetValue(slice, out var one)) origins.Add(one);
            }
            else
            {
                foreach (var pair in _origins) origins.Add(pair.Value);
            }
            foreach (var origin in origins)
            {
                TuneRequest[] forgotten;
                lock (origin)
                {
                    forgotten = new TuneRequest[origin.Outstanding.Count];
                    origin.Outstanding.Values.CopyTo(forgotten, 0);
                    origin.Outstanding.Clear();
                }
                foreach (var request in forgotten) request.Settle(RequestFate.Unknown);
            }
        }

        /// <summary>
        /// The radio reported <paramref name="slice"/> on <paramref name="mhz"/>
        /// (FlexLib's <c>Slice.FrequencyReported</c>, every status arrival).
        /// The radio never sends the client that tuned a status for its own
        /// tune (MIGRATION.md item 26), so a status that moved the slice is a
        /// move from elsewhere, whatever its number (repair round 3, repair 1).
        /// One at the frequency already standing moved nothing (builder's
        /// choice) and is not counted.
        /// </summary>
        private void NoteFrequencyReport(Slice slice, double mhz, bool changed)
        {
            if (!changed) return;
            var origin = OriginOf(slice);
            lock (origin) origin.FromElsewhere++;
        }

        /// <summary>The slice <paramref name="target"/> tunes now, as the setters choose it; null when there is none.</summary>
        private Slice? TargetSliceNow(TuneTarget target)
        {
            int vfo = target == TuneTarget.Shown && ShowingXmitFrequency ? _TXVFO : _RXVFO;
            var slices = mySlices;
            if (slices == null) return null;
            lock (slices) return vfo >= 0 && vfo < slices.Count ? slices[vfo] : null;
        }

        private sealed class ProvenanceMark
        {
            public ProvenanceMark(FlexBase rig, Slice? slice, long fromElsewhere, long made, long falls)
            {
                Rig = rig; Slice = slice; FromElsewhere = fromElsewhere; Made = made; Falls = falls;
            }
            public FlexBase Rig { get; }
            public Slice? Slice { get; }
            public long FromElsewhere { get; }
            public long Made { get; }
            public long Falls { get; }
        }

        /// <summary>
        /// A mark on the slice <paramref name="target"/> tunes now, for one
        /// layer visit: that very slice, how many of its status reports so far
        /// moved it, how many requests of ours were made on it, and the
        /// connection falls counted. Pass it to
        /// <see cref="ReportedFromElsewhereSince"/> and
        /// <see cref="OtherRequestsSince"/>.
        /// </summary>
        public object FrequencyProvenanceMark(TuneTarget target)
        {
            long falls = Interlocked.Read(ref _connectionFalls);
            var slice = TargetSliceNow(target);
            if (slice == null) return new ProvenanceMark(this, null, 0, 0, falls);
            var origin = OriginOf(slice);
            lock (origin) return new ProvenanceMark(this, slice, origin.FromElsewhere, origin.Made, falls);
        }

        /// <summary>Whether <paramref name="mark"/> is this rig's, on a slice, with no connection fall since.</summary>
        private bool UsableMark(object mark, out ProvenanceMark m)
        {
            m = (mark as ProvenanceMark)!;
            return m != null && ReferenceEquals(m.Rig, this) && m.Slice != null
                && Interlocked.Read(ref _connectionFalls) == m.Falls;
        }

        /// <summary>
        /// Whether a status report has moved the marked slice since
        /// <paramref name="mark"/> was taken. True for a mark with no slice,
        /// one this rig did not make, or one taken before a connection fall:
        /// nothing can be vouched for.
        /// </summary>
        public bool ReportedFromElsewhereSince(object mark)
        {
            if (!UsableMark(mark, out var m)) return true;
            var origin = OriginOf(m.Slice!);
            lock (origin) return origin.FromElsewhere != m.FromElsewhere;
        }

        /// <summary>
        /// How many requests of ours were made on the marked slice since
        /// <paramref name="mark"/> that are not among <paramref name="own"/>:
        /// tunes from another door, which mean the frequency is no longer only
        /// the caller's (repair round 3, repair 1). -1 when the mark cannot be
        /// vouched for (as <see cref="ReportedFromElsewhereSince"/>).
        /// </summary>
        public long OtherRequestsSince(object mark, IReadOnlyCollection<TuneRequest> own)
        {
            if (!UsableMark(mark, out var m)) return -1;
            long ownSince = 0;
            foreach (var request in own)
                if (ReferenceEquals(request.Slice, m.Slice) && request.Serial > m.Made) ownSince++;
            var origin = OriginOf(m.Slice!);
            long made;
            lock (origin) made = origin.Made - m.Made;
            return made - ownSince;
        }
    }
}
