using System;
using System.Diagnostics;
using JJTrace;
using Radios.Listenback;

namespace Radios
{
    /// <summary>
    /// How much receive audio never arrived, measured from the radio's own
    /// packet timestamps.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A packet the NETWORK lost never reaches PortAudio, so <c>statusFlags</c>
    /// cannot see it and neither can the playback queue's own meters: our
    /// decoder simply splices two non-adjacent 10 ms packets together, and the
    /// waveform step at the splice IS a click. This is the only instrument that
    /// sees that, and Track B built the first version of it on 2026-08-18 (#29).
    /// (Since #1155 a gap of up to <see cref="ReceiveGap.ConcealCapFrames"/>
    /// frames is concealed rather than spliced; longer ones are still spliced.
    /// This meter counts the loss either way, because concealment makes up
    /// audio, it does not recover what was sent.)
    /// </para>
    /// <para>
    /// <b>Rewritten 2026-09-02 (#473) because the timestamps will not carry the
    /// weight the first version put on them.</b> FlexLib forms the key as
    /// <c>TimestampInt + TimestampFrac / 2^16</c> (RXAudioStream.AddRXData). The
    /// integer half is UTC seconds — the 2026-09-01 captures print keys such as
    /// 1788304852.0000153, and 1788304852 is that evening. The fractional half
    /// is NOT a fraction of a second: measured against the wall clock in those
    /// same captures it advances only about 0.147 over a second of audio, so a
    /// step in it converts to nothing, least of all to milliseconds.
    /// </para>
    /// <para>
    /// <b>What that cost.</b> At each UTC second the key therefore jumps by the
    /// ~0.853 the fractional part never covered, and the old meter reported that
    /// jump as "consumed packet timestamps stepped 852.7 ms — audio between
    /// those timestamps never arrived". That is the figure #473 asked to have
    /// accounted for, and the account is that it is not a gap. Three
    /// confirmations, all from the evening's own traces:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// the discontinuity COUNT equals the stream's length in seconds, exactly:
    /// 12,772 packets and 128 discontinuities; 76,881 and 768; 2,607 and 26.
    /// One per second, on every stream.
    /// </description></item>
    /// <item><description>
    /// largest step + 99 x nominal step is 1.000 on every stream, to within a
    /// few percent. That is what a second boundary looks like at a hundred
    /// packets a second, and it is not what a lost-audio gap looks like.
    /// </description></item>
    /// <item><description>
    /// taken at face value it claims 108 of 128 seconds of audio never arrived,
    /// in a stream whose playback queue ran dry six times. Two instruments
    /// disagreeing by that margin means one of them is wrong, and the queue's
    /// is the one that counts device buffers it filled itself.
    /// </description></item>
    /// </list>
    /// <para>
    /// The "nominal" step it compared against was a running MINIMUM, so a single
    /// anomalously small step poisoned it for the rest of the session — one
    /// capture ended up flagging 119,428 of 130,067 packets as discontinuities.
    /// </para>
    /// <para>
    /// <b>What this measures instead.</b> Only the integer half is trusted, and
    /// it is used as a clock rather than as a ruler: count the packets consumed
    /// within each UTC second, and judge each pair of neighbouring complete
    /// seconds against the stream's nominal packet rate by
    /// <see cref="SecondPairRule"/>, the rule the take's own witness uses.
    /// </para>
    /// <para>
    /// <b>Why pairs against the nominal rate, not each second against the
    /// busiest (#885).</b> Until 2026-12-18 a second holding fewer packets than
    /// the busiest one was counted as lost audio. Over LAN an 8600's receive
    /// stream puts 99, 100 or 101 packets in a UTC second while losing nothing
    /// (measured on the 2026-11-04 takes bench), so every LAN session whose
    /// busiest second held 101 reported about three seconds of missing audio,
    /// at error level. A packet that lands in the neighbouring second leaves a
    /// pair's total alone, so a pair jitters by a packet or two while a real
    /// loss of eight or more shows wherever it falls. <b>The cost, accepted:</b>
    /// this meter has no packet counter, so a loss of fewer than
    /// <see cref="SecondPairRule.Shortfall"/> packets in a pair is no longer
    /// reported here.
    /// </para>
    /// </remarks>
    public sealed class ReceiveContinuityMeter
    {
        private readonly int _nominalPerSecond; // the stream's packet rate: ten millisecond packets
        private long _second;            // UTC second being counted, 0 = not started
        private long _inSecond;          // packets consumed in it
        private long _peakPerSecond;     // busiest complete second, for the log only (#885)
        private long _secondsJudged;     // complete seconds counted
        private long _packetsJudged;     // packets in those seconds
        private long _shortSeconds;      // complete seconds that came up short
        private long _skippedSeconds;    // whole seconds the key stepped over
        private bool _firstSecondClosed; // the leading partial second is done
        private bool _shortLogged;
        private long _packetCount;
        private long _missingPackets;    // shortfall of the seconds counted short
        private long _prevSecond;        // the last complete second judged, 0 = none to pair with
        private long _prevCount;         // its packets
        private bool _prevCountedShort;  // already counted, so a second pair cannot count it twice

        /// <param name="packetsPerSecond">The stream's nominal packet rate. The
        /// radio sends 10 ms Opus packets on receive, so 100.</param>
        public ReceiveContinuityMeter(int packetsPerSecond = 100)
        {
            if (packetsPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(packetsPerSecond));
            _nominalPerSecond = packetsPerSecond;
        }

        /// <summary>The nominal packet rate this meter judges seconds against.</summary>
        public int NominalPerSecond { get { return _nominalPerSecond; } }

        /// <summary>Every packet this meter was shown.</summary>
        public long PacketCount { get { return _packetCount; } }

        /// <summary>
        /// Packets in the busiest whole second, for the diagnostic log. No
        /// longer the yardstick (#885): see <see cref="NominalPerSecond"/>.
        /// Zero until a whole second has closed.
        /// </summary>
        public long PeakPerSecond { get { return _peakPerSecond; } }

        /// <summary>Whole seconds judged. The leading partial second is not one.</summary>
        public long SecondsJudged { get { return _secondsJudged; } }

        /// <summary>
        /// Whole seconds counted short: in a neighbouring pair that fell at least
        /// <see cref="SecondPairRule.Shortfall"/> packets below two seconds at
        /// the nominal rate, and themselves below that rate.
        /// </summary>
        public long ShortSeconds { get { return _shortSeconds; } }

        /// <summary>Whole seconds the timestamps stepped straight over.</summary>
        public long SkippedSeconds { get { return _skippedSeconds; } }

        /// <summary>
        /// Packets that should have been in the seconds counted short and were
        /// not: for each of <see cref="ShortSeconds"/>, the nominal rate less
        /// what it held. A second's jitter outside such a pair adds nothing
        /// (#885), and neither does a whole second the key stepped over, which
        /// <see cref="SkippedSeconds"/> counts.
        /// </summary>
        public long MissingPackets { get { return _missingPackets; } }

        /// <summary>
        /// <see cref="MissingPackets"/> as audio, in milliseconds at the nominal
        /// packet rate.
        /// </summary>
        public double MissingMilliseconds
        {
            get
            {
                return _missingPackets * 1000.0 / _nominalPerSecond;
            }
        }

        /// <summary>Start over. Called at the top of every remote-audio run.</summary>
        public void Reset()
        {
            _second = 0;
            _inSecond = 0;
            _peakPerSecond = 0;
            _secondsJudged = 0;
            _packetsJudged = 0;
            _shortSeconds = 0;
            _skippedSeconds = 0;
            _firstSecondClosed = false;
            _shortLogged = false;
            _packetCount = 0;
            _missingPackets = 0;
            _prevSecond = 0;
            _prevCount = 0;
            _prevCountedShort = false;
        }

        /// <summary>
        /// Forget which second we were in, keeping the totals. Used when the
        /// poll loop deliberately jumps to the newest packet at stream start —
        /// the second it lands in is partial and must not be judged.
        /// </summary>
        public void Rearm()
        {
            _second = 0;
            _inSecond = 0;
            _firstSecondClosed = false;
            _prevSecond = 0;   // the next judged second has no neighbour to pair with
        }

        /// <summary>
        /// Record one consumed packet by its timestamp key. Called on the
        /// receive poll thread, once per packet.
        /// </summary>
        public void Consume(double timestampKey)
        {
            long second = (long)Math.Floor(timestampKey);
            _packetCount++;
            if (_second == 0)
            {
                _second = second;
            }
            else if (second != _second)
            {
                CloseSecond(second);
            }
            _inSecond++;
        }

        private void CloseSecond(long nextSecond)
        {
            if (!_firstSecondClosed)
            {
                // The first second is partial — the stream started part way
                // through it — so it is closed and discarded rather than judged
                // against seconds that were whole.
                _firstSecondClosed = true;
            }
            else
            {
                _secondsJudged++;
                _packetsJudged += _inSecond;
                if (_inSecond > _peakPerSecond) _peakPerSecond = _inSecond;
                bool countedShort = false;
                // Judged in neighbouring pairs (#885), never across a skipped
                // second or a re-arm.
                if (_prevSecond != 0 && _prevSecond == _second - 1)
                {
                    var (prevShort, thisShort) = SecondPairRule.Judge(_prevCount, _inSecond, _nominalPerSecond);
                    if (prevShort && !_prevCountedShort) CountShort(_prevCount);
                    if (thisShort) { CountShort(_inSecond); countedShort = true; }
                }
                _prevSecond = _second;
                _prevCount = _inSecond;
                _prevCountedShort = countedShort;
            }

            long skipped = nextSecond - _second - 1;
            if (skipped > 0)
            {
                // The key stepped over whole UTC seconds. That is a real outage,
                // and it is measured in seconds rather than inferred from a
                // fractional part that does not mean what it looks like.
                _skippedSeconds += skipped;
                Tracing.TraceLine("remoteAudioProc: the receive stream skipped " + skipped
                    + " whole second(s) of audio — the packet timestamps went from "
                    + _second + " to " + nextSecond, TraceLevel.Error);
            }

            _second = nextSecond;
            _inSecond = 0;
        }

        private void CountShort(long held)
        {
            _shortSeconds++;
            _missingPackets += _nominalPerSecond - held;
            if (_shortLogged) return;
            _shortLogged = true;
            Tracing.TraceLine("remoteAudioProc: first short second on the receive"
                + " stream — " + held + " packets consumed where "
                + _nominalPerSecond + " is this stream's full second, so about "
                + ((_nominalPerSecond - held) * 1000.0 / _nominalPerSecond).ToString("F0")
                + " ms of audio never arrived. Splicing across it is audible as a"
                + " click. Further short seconds are counted silently; totals are"
                + " logged when the stream stops.", TraceLevel.Error);
        }

        /// <summary>
        /// One line at stream shutdown: was the receive stream continuous? A
        /// clean run is evidence too — it acquits the network and points the
        /// click hunt at the playback side, where PortAudio's status flags and
        /// the playback queue's own silence meters live.
        /// </summary>
        public void TraceSummary()
        {
            if (_packetCount == 0)
            {
                Tracing.TraceLine("remoteAudioProc continuity summary: no receive packets consumed",
                    TraceLevel.Info);
                return;
            }
            if (_secondsJudged == 0 || _peakPerSecond == 0)
            {
                Tracing.TraceLine("remoteAudioProc continuity summary: "
                    + _packetCount + " packets consumed, but the stream did not last a whole"
                    + " UTC second, so there is nothing to judge its continuity against",
                    TraceLevel.Info);
                return;
            }

            long missing = MissingPackets;
            Tracing.TraceLine("remoteAudioProc continuity summary: "
                + _packetCount + " packets consumed, " + _nominalPerSecond
                + " packets in a full second (the busiest held " + _peakPerSecond + "), "
                + _secondsJudged + " whole second(s) judged; "
                + _shortSeconds + " came up short and " + _skippedSeconds
                + " whole second(s) were skipped entirely — "
                + MissingMilliseconds.ToString("F0") + " ms of receive audio never arrived"
                + (missing == 0 ? " (the network delivered a continuous stream)" : ""),
                missing == 0 && _skippedSeconds == 0 ? TraceLevel.Info : TraceLevel.Error);
        }
    }
}
