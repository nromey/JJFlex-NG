#nullable enable
using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// FlexBase, what a typed change on the Frequency field belongs to (#1429,
    /// repair round 1, the Codex check's blocker 3).
    /// </summary>
    public partial class FlexBase
    {
        /// <summary>
        /// What the Frequency field tunes right now, as an identity: whether
        /// the transmit frequency is shown (T), the receive and transmit slices
        /// by object and by position, the radio, its command connection and
        /// the connection falls counted. Two tokens are equal only when every
        /// part is the same, so a change of any of them, at an equal
        /// frequency, ends a typed change rather than letting it apply to
        /// something it was not typed for.
        /// </summary>
        /// <remarks>
        /// The rig wrapper outlives a reconnect and a roster position outlives
        /// the slice that held it, so neither is an identity on its own: the
        /// command connection and the falls counter see a reconnect, the slice
        /// objects a slice replaced at the same position. Never throws; a part
        /// that cannot be read is null.
        /// </remarks>
        public object TuningTargetToken()
        {
            Slice? rx = null, tx = null;
            int rxVfo = _RXVFO, txVfo = _TXVFO;
            var slices = mySlices;
            if (slices != null)
            {
                lock (slices)
                {
                    if (rxVfo >= 0 && rxVfo < slices.Count) rx = slices[rxVfo];
                    if (txVfo >= 0 && txVfo < slices.Count) tx = slices[txVfo];
                }
            }
            var radio = theRadio;
            CommandConnection? connection = null;
            try { connection = radio?.CurrentCommandConnection; }
            catch (Exception) { }
            return new TuningTarget(ShowingXmitFrequency, rxVfo, txVfo, rx, tx, radio, connection,
                System.Threading.Interlocked.Read(ref _connectionFalls));
        }

        /// <summary>
        /// The parts of <see cref="TuningTargetToken"/>, compared by reference
        /// where they are objects.
        /// </summary>
        private sealed class TuningTarget : IEquatable<TuningTarget>
        {
            private readonly bool _transmitShown;
            private readonly int _rxVfo, _txVfo;
            private readonly object? _rx, _tx, _radio, _connection;
            private readonly long _falls;

            public TuningTarget(bool transmitShown, int rxVfo, int txVfo, object? rx, object? tx,
                object? radio, object? connection, long falls)
            {
                _transmitShown = transmitShown;
                _rxVfo = rxVfo;
                _txVfo = txVfo;
                _rx = rx;
                _tx = tx;
                _radio = radio;
                _connection = connection;
                _falls = falls;
            }

            public bool Equals(TuningTarget? other) =>
                other != null
                && _transmitShown == other._transmitShown
                && _rxVfo == other._rxVfo && _txVfo == other._txVfo
                && ReferenceEquals(_rx, other._rx) && ReferenceEquals(_tx, other._tx)
                && ReferenceEquals(_radio, other._radio)
                && ReferenceEquals(_connection, other._connection)
                && _falls == other._falls;

            public override bool Equals(object? obj) => Equals(obj as TuningTarget);

            public override int GetHashCode() => HashCode.Combine(_transmitShown, _rxVfo, _txVfo, _falls);

            public override string ToString() =>
                (_transmitShown ? "transmit" : "receive") + " rx=" + _rxVfo + " tx=" + _txVfo + " falls=" + _falls;
        }
    }
}
