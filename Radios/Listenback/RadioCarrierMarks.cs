#nullable enable
using System;
using Flex.Smoothlake.FlexLib;

namespace Radios.Listenback;

/// <summary>
/// The off-air take's "radio keyed" marker, from the radio's own interlock
/// reports (#1444, repair round six, blocking 4): the carrier is up from the
/// radio's TRANSMITTING report for this client, and down at its next report of
/// any other state. The same reading the check's key confirmation uses
/// (<see cref="InterlockReports.TransmittingReportedSince"/>), so there is one
/// notion of "the radio is transmitting for us".
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not FlexLib's transmit edge.</b> The take marked
/// <c>radio-TransmitChange</c> from FlexLib's Mox, which rises on the radio's
/// <c>PTT_REQUESTED</c>, before anything is on the air, and can fall while our
/// carrier is still up (a second station's refused <c>xmit 0</c> was seen to do
/// it on the bench). A span called radio-keyed must be one the radio said it
/// transmitted. The app's own PTT command keeps its own marker, named as a
/// command (<c>application-PTT-command</c>).
/// </para>
/// <para>
/// Each take carries <see cref="EvidenceKey"/> so a reader knows which marker
/// it holds (<see cref="TakeTimeline.KeyedSpans"/>).
/// </para>
/// </remarks>
internal sealed class RadioCarrierMarks : IDisposable
{
    /// <summary>The keying marker's source for the radio's own carrier report.</summary>
    public const string Source = "radio-interlock-transmitting";
    /// <summary>The header key naming which keying marker a take holds.</summary>
    public const string EvidenceKey = "keying-evidence";
    /// <summary><see cref="EvidenceKey"/>'s value for a take whose radio-keyed marker is <see cref="Source"/>.</summary>
    public const string EvidenceInterlock = "radio-interlock";
    /// <summary>The marker every take before repair round six wrote, from FlexLib's Mox.</summary>
    public const string LegacySource = "radio-TransmitChange";

    private readonly CommandConnection? _connection;
    private readonly Func<uint> _ours;
    private readonly Action<bool> _edge;
    private readonly Action<CommandConnection> _onReport;
    private readonly object _gate = new();
    private bool _up;
    private long _mark;
    private int _disposed;

    /// <param name="connection">The command connection the take runs on; reports on any other are not this take's.</param>
    /// <param name="ours">This client's handle, read at each report (<see cref="FlexBase.OwnClientHandle"/>).</param>
    /// <param name="edge">Called with true when the carrier rises and false when it falls, on the transport's receive thread.</param>
    internal RadioCarrierMarks(CommandConnection? connection, Func<uint> ours, Action<bool> edge)
    {
        _connection = connection;
        _ours = ours;
        _edge = edge;
        // Counted from now: a TRANSMITTING reported before the take began is
        // not this take's carrier.
        _mark = InterlockReports.Sequence;
        _onReport = OnReport;
        InterlockReports.Reported += _onReport;
    }

    /// <summary>Whether the radio's last word for this take is that our carrier is up.</summary>
    internal bool Up { get { lock (_gate) return _up; } }

    private void OnReport(CommandConnection connection)
    {
        if (_connection == null || !ReferenceEquals(connection, _connection)) return;
        var last = InterlockReports.LastOn(connection);
        if (last == null) return;
        bool? edge = null;
        lock (_gate)
        {
            if (_disposed != 0) return;
            bool transmitting = last.State == "TRANSMITTING";
            if (!_up && transmitting && InterlockReports.TransmittingReportedSince(connection, _mark, _ours()))
            {
                _up = true;
                edge = true;
            }
            // Down at the radio's next report of any other state (UNKEY_REQUESTED
            // included, so a span never outlasts the carrier), or at a
            // TRANSMITTING that names another client's handle.
            else if (_up && (!transmitting || !InterlockReports.TransmittingReportedSince(connection, last.Sequence - 1, _ours())))
            {
                _up = false;
                _mark = last.Sequence;
                edge = false;
            }
        }
        if (edge is bool e)
            try { _edge(e); } catch (Exception ex) { JJTrace.Tracing.TraceLine("RadioCarrierMarks: " + ex.Message, System.Diagnostics.TraceLevel.Warning); }
    }

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
        InterlockReports.Reported -= _onReport;
    }
}
