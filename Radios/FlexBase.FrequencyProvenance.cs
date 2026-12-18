#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// FlexBase, where a slice's frequency came from (#1429, the steps 6 to 8
    /// repair round 2, repair 2; the layers recheck's blocker 1).
    /// </summary>
    /// <remarks>
    /// <para>A JJ key layer's Escape may put back only a frequency the layer is
    /// still responsible for. Until this round the layer kept the numbers it
    /// had asked for, and a number is not an origin: after two steps, another
    /// client stepping back to the first step's number looked like the layer's
    /// own work, and so did another client tuning to the number of a step the
    /// radio had refused. Escape then wrote the opening frequency over that
    /// client's move.</para>
    /// <para>So each request of ours is now an object with a fate
    /// (<see cref="TuneRequest"/>: pending, accepted, refused), settled where
    /// the radio's answer already arrives (<c>AnswerTune</c>), and each slice
    /// counts the radio's frequency reports that are not the answer to one of
    /// our own requests still outstanding (<see cref="FrequencyProvenanceMark"/>,
    /// <see cref="ReportedFromElsewhereSince"/>). Our own publications of a
    /// reply, and a reconcile's rerun of the handler, are not reports. No
    /// clock is consulted: the order of answers and reports decides.</para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>What became of one of our tune requests.</summary>
        public enum RequestFate
        {
            /// <summary>Asked for, not answered yet (or its answer never came).</summary>
            Pending,
            /// <summary>The radio acknowledged it.</summary>
            Accepted,
            /// <summary>Refused, here or by the radio: it never moved the slice.</summary>
            Refused,
        }

        /// <summary>
        /// One tune request of ours, by identity: the slice it was made on,
        /// its request id there, the frequency asked for, and its fate.
        /// </summary>
        public sealed class TuneRequest
        {
            private int _fate = (int)RequestFate.Pending;

            internal TuneRequest(Slice slice, long id, ulong hz)
            {
                Slice = slice;
                Id = id;
                Hz = hz;
            }

            internal Slice Slice { get; }
            internal long Id { get; }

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

        /// <summary>One slice's provenance: the reports from elsewhere, and our requests still outstanding.</summary>
        private sealed class SliceOrigin
        {
            public long FromElsewhere;
            public readonly Dictionary<long, TuneRequest> Outstanding = new();
        }

        /// <summary>
        /// How many unanswered requests a slice remembers. A request whose
        /// answer never comes is dropped oldest first; its fate stays Pending.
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

        /// <summary>A Freq notification of our own making (a reply published, a reconcile), not the radio's report.</summary>
        [System.ThreadStatic] private static bool t_ownFrequencyNotice;

        /// <summary>A new request of ours on <paramref name="slice"/>, outstanding until it is answered.</summary>
        private TuneRequest NoteRequestMade(Slice slice, long id, ulong hz)
        {
            var request = new TuneRequest(slice, id, hz);
            var origin = OriginOf(slice);
            lock (origin)
            {
                origin.Outstanding[id] = request;
                if (origin.Outstanding.Count > OutstandingRequestsKept)
                {
                    long oldest = long.MaxValue;
                    foreach (long k in origin.Outstanding.Keys) if (k < oldest) oldest = k;
                    origin.Outstanding.Remove(oldest);
                }
            }
            return request;
        }

        /// <summary>Request <paramref name="id"/> on <paramref name="slice"/> has its final answer.</summary>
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
        /// The radio reported <paramref name="slice"/> on <paramref name="hz"/>.
        /// The answer to one of our requests still outstanding (its echo) is
        /// ours; any other report is a move from elsewhere: another client, the
        /// radio's knob, or a change the radio made before it ran our tune.
        /// </summary>
        private void NoteFrequencyReport(Slice slice, ulong hz)
        {
            var origin = OriginOf(slice);
            lock (origin)
            {
                foreach (var request in origin.Outstanding.Values)
                    if (request.Hz == hz) return;
                origin.FromElsewhere++;
            }
        }

        /// <summary>Run <paramref name="publish"/>, whose Freq notification is ours and not a report.</summary>
        private static void AsOwnFrequencyNotice(System.Action publish)
        {
            bool was = t_ownFrequencyNotice;
            t_ownFrequencyNotice = true;
            try { publish(); }
            finally { t_ownFrequencyNotice = was; }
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
            public ProvenanceMark(Slice? slice, long fromElsewhere) { Slice = slice; FromElsewhere = fromElsewhere; }
            public Slice? Slice { get; }
            public long FromElsewhere { get; }
        }

        /// <summary>
        /// A mark on the slice <paramref name="target"/> tunes now: that very
        /// slice, and how many of its frequency reports so far came from
        /// elsewhere. Pass it to <see cref="ReportedFromElsewhereSince"/>.
        /// </summary>
        public object FrequencyProvenanceMark(TuneTarget target)
        {
            var slice = TargetSliceNow(target);
            if (slice == null) return new ProvenanceMark(null, 0);
            var origin = OriginOf(slice);
            lock (origin) return new ProvenanceMark(slice, origin.FromElsewhere);
        }

        /// <summary>
        /// Whether the marked slice has had a frequency report from elsewhere
        /// since <paramref name="mark"/> was taken. True for a mark with no
        /// slice, or one this rig did not make: nothing can be vouched for.
        /// </summary>
        public bool ReportedFromElsewhereSince(object mark)
        {
            if (mark is not ProvenanceMark m || m.Slice == null) return true;
            var origin = OriginOf(m.Slice);
            lock (origin) return origin.FromElsewhere != m.FromElsewhere;
        }
    }
}
