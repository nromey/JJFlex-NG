#nullable enable
using System;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

/// <summary>
/// The radio's answer to an Audio Check's own power write before it keys
/// (#1444): <see cref="Accepted"/> only when every write the check made went
/// out and the radio acknowledged each one; otherwise
/// <see cref="NotAccepted"/> says why, for the trace.
/// </summary>
public readonly record struct CheckPowerWriteAnswer(bool Accepted, string? NotAccepted)
{
    internal static CheckPowerWriteAnswer Yes => new(true, null);
    internal static CheckPowerWriteAnswer No(string why) => new(false, why);

    /// <summary>
    /// On <see cref="Accepted"/>, the power the radio accepted, held until the
    /// check's key goes out (#1444, repair round two): the check binds its key to
    /// it (<see cref="FlexBase.KeyBoundToPowerClaim"/>) and releases it if it does
    /// not key. Null when not accepted.
    /// </summary>
    public CheckPowerClaim? Claim { get; init; }

    /// <summary>
    /// Refused twice under the operator's own Dummy Load (#1444, repair round
    /// six, S4): the transmit power the radio itself last reported, when above
    /// zero. Null otherwise, and always null when accepted.
    /// </summary>
    public int? RadioReportsPowerUnderDummyLoad { get; init; }
}

public partial class FlexBase
{
    /// <summary>
    /// Make an Audio Check's power writes (the dummy load's zero, or the check's
    /// own power) and wait, bounded, for the radio to accept them (#1444). The
    /// check keys only on <see cref="CheckPowerWriteAnswer.Accepted"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> Test your microphone promises nothing goes on the air. Until
    /// this, the check wrote zero through FlexLib's setters and keyed in the same
    /// step: FlexLib caches the value before the radio answers and discards the
    /// answer, so a zero the radio refused was never seen, and the test keyed at
    /// the power the radio still had.
    /// </para>
    /// <para>
    /// <b>How.</b> The same reply-bearing path a check's restore uses
    /// (<see cref="RestoreWriteReplies"/>, through <see cref="EnqueueSettingWrite"/>):
    /// while it is open, the setters' power writes go out as the commands
    /// FlexLib would send (<c>transmit set rfpower=</c>, <c>transmit set tunepower=</c>),
    /// each with its reply, and FlexLib's cache moves only when the radio accepts.
    /// No second mechanism: the power caps' hold reads the same writes. A queue
    /// gate counts the writes as they run and withholds one whose connection is
    /// no longer the one the check asked on.
    /// </para>
    /// <para>
    /// Not accepted when: nothing went out; a write threw, was not sent, or was
    /// withheld; the radio rejected one; no answer came within
    /// <see cref="RestoreWriteWait"/> (once for the queue, once for the replies,
    /// so the whole wait is bounded); or the connection changed or fell by the
    /// time the answers were in. Never blocks the caller's thread: the writes
    /// are queued on it, synchronously, and the rest is awaited.
    /// </para>
    /// </remarks>
    /// <param name="name">For the trace.</param>
    /// <param name="writes">The setter calls, made on the caller's thread.</param>
    public Task<CheckPowerWriteAnswer> CheckPowerWriteAcceptedAsync(string name, Action writes) =>
        CheckPowerWriteAcceptedAsync(name, writes, null);

    /// <summary>
    /// <see cref="CheckPowerWriteAcceptedAsync(string, Action)"/> on a claim
    /// already open (#1444, repair round five): the arrangements open theirs
    /// before the transmit route is written, so the route and the power are
    /// held in one claim. Closed here when not accepted, as a fresh one is.
    /// </summary>
    private async Task<CheckPowerWriteAnswer> CheckPowerWriteAcceptedAsync(string name, Action writes, CheckPowerClaim? opened)
    {
        // The writes are always made, as they were before this wait existed, so
        // the check's put-back has the same change to put back whatever the
        // answer; only the judging is new.
        var radio = opened?.Radio ?? theRadio;
        var connection = opened != null ? opened.Connection as CommandConnection : radio?.CurrentCommandConnection;
        string? ConnectionGone() =>
            radio == null || !ReferenceEquals(theRadio, radio) || !radio.Connected
                || !ReferenceEquals(radio.CurrentCommandConnection, connection)
            ? "no radio is connected, or the connection changed before the power write went out"
            : null;

        // The claim watches from before the first write (repair round two): the
        // writes made here, on this thread, set what it holds; any other transmit
        // power write from now on breaks it.
        var claim = opened ?? (radio == null ? null : new CheckPowerClaim(this, radio, connection, name));
        var answer = await WritesAcceptedAsync(name, writes, radio, ConnectionGone, claim).ConfigureAwait(false);
        if (!answer.Accepted || claim == null)
        {
            claim?.Close();
            return answer;
        }
        // Accepted, and nothing has written another power since the writes: the
        // radio's own reports count from here on, and its reading must already
        // agree. Then the one last look before the claim is handed over.
        claim.Arm(readingMustAgree: true);
        if (CheckPowerClaimRefusal(claim) is { } changed)
        {
            claim.Close();
            return TraceCheckPower(name, CheckPowerWriteAnswer.No(changed));
        }
        return answer with { Claim = claim };
    }

    /// <summary>
    /// The check's zero under the operator's own Dummy Load, asked once more
    /// when the radio refuses it (#1444, repair round six, S4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The operator's Dummy Load is theirs: the check neither
    /// engages nor releases it, so its zero is asserted with its reply and
    /// keyed on only once accepted (repair round two). A radio that refused
    /// that zero once used to end the check there, though nothing about the
    /// operator's choice had changed.
    /// </para>
    /// <para>
    /// <b>Exactly one retry, and only while nothing has moved.</b> The second
    /// try is a fresh claim on the same reply-bearing path, which writes the
    /// zero whatever FlexLib's cache reads. It is made only when, after the
    /// first refusal: <paramref name="stillThisStart"/> holds (the window's
    /// start lease and radio); the radio and its command connection are the
    /// ones the first try asked on, and connected; the Dummy Load is still on;
    /// and nothing changed a power in between, whether the operator's own write
    /// through the app, a write the app made for anything but this zero (a
    /// Dummy Load release puts both powers back that way), or the radio
    /// reporting a different transmit power than it last reported. These are
    /// watched from before the first write; the second try's own claim
    /// watches from its own opening.
    /// </para>
    /// <para>
    /// Nothing is put back by either try: the zero is what the operator's own
    /// Dummy Load already asks of the radio.
    /// </para>
    /// <para>
    /// <b>Refused twice</b>, the answer is the second refusal, carrying
    /// <see cref="CheckPowerWriteAnswer.RadioReportsPowerUnderDummyLoad"/> when
    /// the radio's own last report on this connection (never FlexLib's cache)
    /// is a transmit power above zero, and a reason code is traced.
    /// </para>
    /// </remarks>
    /// <param name="name">For the trace.</param>
    /// <param name="stillThisStart">The caller's own currency: its start lease and its radio.</param>
    public async Task<CheckPowerWriteAnswer> CheckZeroUnderOperatorsDummyLoadAsync(string name, Func<bool> stillThisStart)
    {
        var radio = theRadio;
        var connection = radio?.CurrentCommandConnection;
        using var between = new BetweenZeroTries(this, connection);
        void Zero()
        {
            between.OwnWrite(true);
            try { using (AppInitiatedSettingChanges()) XmitPower = 0; }
            finally { between.OwnWrite(false); }
        }

        var first = await CheckPowerWriteAcceptedAsync(name, Zero).ConfigureAwait(false);
        if (first.Accepted) return first;
        // The second try's claim is OPENED before the last look (repair round
        // seven, Codex's tenth recheck): from its opening it sees every power
        // write, route and report itself, and the watch above has seen
        // everything before it, so nothing falls between the last look and the
        // claim. Opened on the first try's radio and connection; the look below
        // refuses when those are not current, and the claim is closed then.
        string secondName = name + " (asked once more)";
        var secondClaim = radio == null ? null : new CheckPowerClaim(this, radio, connection, secondName);
        string? noRetry =
            !stillThisStart() ? "the check's start is no longer this window's"
            : radio == null || !ReferenceEquals(theRadio, radio) || !radio.Connected
                || !ReferenceEquals(radio.CurrentCommandConnection, connection)
                ? "the radio or its command connection changed"
            : !DummyLoadMode ? "the operator's Dummy Load is no longer on"
            : between.Changed;
        if (noRetry != null)
        {
            secondClaim?.Close();
            Tracing.TraceLine("Check power " + name + ": the radio refused the zero; not asked again: " + noRetry,
                System.Diagnostics.TraceLevel.Warning);
            return first;
        }
        Tracing.TraceLine("Check power " + name + ": the radio refused the zero under the operator's Dummy Load; asking once more",
            System.Diagnostics.TraceLevel.Info);
        var second = await CheckPowerWriteAcceptedAsync(secondName, Zero, secondClaim).ConfigureAwait(false);
        if (second.Accepted) return second;
        // The reason is read only from what THIS connection's radio reported
        // during this start (repair round seven): a power it reported before
        // the first try, or on another connection, says nothing about this one.
        if (between.RfReportedSinceStart is int reported && reported > 0)
        {
            // WORDS ITEM for Codex (#1444, repair round six, S4): the line after
            // the usual refusal, saying the Dummy Load is on but the radio
            // reports power above zero. No lexicon key yet: a new audio key
            // would change audio.json, so only this reason code is traced.
            Tracing.TraceLine("Check power " + name + ": reason dummy-load-on-radio-reports-power: the radio refused the zero twice"
                + " and reports transmit power " + reported.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " under the operator's Dummy Load", System.Diagnostics.TraceLevel.Warning);
            return second with { RadioReportsPowerUnderDummyLoad = reported };
        }
        return second;
    }

    /// <summary>
    /// What moved a power around the first try of the zero (S4): watched from
    /// before its write to the second try, the zero's own writes excepted.
    /// </summary>
    private sealed class BetweenZeroTries : IDisposable
    {
        private readonly FlexBase _rig;
        private readonly object? _connection;
        private readonly object _gate = new();
        private readonly long _mark = TransmitPowerReports.Sequence;
        private int _ownThread;
        /// <summary>
        /// The zero's own writes asked and not yet noticed (repair round eight,
        /// Step 3): each excuses exactly one setter-shaped notice of transmit
        /// power 0, the one its own send makes, so the excuse is bound to the
        /// zero's own write by SEQUENCE, never by its value alone.
        /// </summary>
        private int _ownZerosOwed;
        private string? _changed;
        private int? _lastRf;  // the radio's last reported power, from its last report before the watch
        private int? _lastTune;  // likewise its tune power (repair round seven)
        private int? _rfSinceStart;  // its last transmit power reported on this connection after the watch began
        private readonly Action<string> _onOperator;
        private readonly Action<string, string> _onApp;
        private readonly Action<CommandConnection, TransmitPowerReports.Report> _onReport;
        private readonly Action<Radio, string, CheckPowerClaim.PowerRoute.Change, bool> _onNoticed;

        internal BetweenZeroTries(FlexBase rig, object? connection)
        {
            _rig = rig;
            _connection = connection;
            _lastRf = TransmitPowerReports.LastRfOn(connection as CommandConnection);
            _lastTune = TransmitPowerReports.LastTuneOn(connection as CommandConnection);
            _onOperator = what => { if (IsPower(what)) Change("the operator changed " + what); };
            _onApp = (what, _) =>
            {
                if (!IsPower(what)) return;
                lock (_gate) if (_ownThread != 0 && _ownThread == Environment.CurrentManagedThreadId) return;
                Change("the app wrote " + what);
            };
            _onReport = (conn, report) =>
            {
                if (!ReferenceEquals(conn, _connection) || report.Sequence <= _mark) return;
                lock (_gate)
                {
                    if (report.Rf is int rf)
                    {
                        if (_lastRf is int last && last != rf)
                            _changed ??= "the radio reported transmit power " + rf.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                + " after " + last.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        _lastRf = rf;
                        _rfSinceStart = rf;
                    }
                    // A different tune power is a change too (repair round seven).
                    if (report.Tune is int tune)
                    {
                        if (_lastTune is int lastTune && lastTune != tune)
                            _changed ??= "the radio reported tune power " + tune.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                + " after " + lastTune.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        _lastTune = tune;
                    }
                }
            };
            // A power write or route this client sent, noticed where it is
            // sent (a raw restore, a profile load, a band's power, a
            // transverter drive, a slice's antenna, designation or removal): a
            // change whatever it writes (repair round seven). Conservative: a
            // change only stops the retry.
            _onNoticed = (radio, command, change, whateverItWrites) =>
            {
                if (_rig.theRadio is not { } mine || !ReferenceEquals(radio, mine)) return;
                // The zero's own setter write is noticed too, on the queue's
                // thread. Excused only while one of the zero's own writes is
                // owed its notice (repair round eight, Codex's eleventh
                // recheck): a transmit power 0 noticed from anything else, a
                // station step's raw command for one, is a change. A raw route
                // (a take's restore) counts whatever it writes.
                if (!whateverItWrites && change.Rf == 0 && change.Tune == null && change.Other == null)
                {
                    lock (_gate)
                    {
                        if (_ownZerosOwed > 0) { _ownZerosOwed--; return; }
                    }
                }
                Change("a power write was sent: " + command);
            };
            rig.OperatorChangedRadioSetting += _onOperator;
            rig.AppInitiatedRadioSettingWritten += _onApp;
            TransmitPowerReports.Reported += _onReport;
            CheckPowerClaim.PowerRouteNoticed += _onNoticed;
        }

        private static bool IsPower(string what) => what is "XmitPower" or "TunePower" or "DummyLoadMode";

        private void Change(string why) { lock (_gate) _changed ??= why; }

        /// <summary>
        /// Around each of the zero's own writes: the thread its setter asks on
        /// (for the app's setting event), and one notice owed (for the send).
        /// </summary>
        internal void OwnWrite(bool on)
        {
            lock (_gate)
            {
                _ownThread = on ? Environment.CurrentManagedThreadId : 0;
                if (on) _ownZerosOwed++;
            }
        }
        internal string? Changed { get { lock (_gate) return _changed; } }

        /// <summary>The transmit power this connection's radio last reported after the watch began; null when it reported none.</summary>
        internal int? RfReportedSinceStart { get { lock (_gate) return _rfSinceStart; } }

        public void Dispose()
        {
            _rig.OperatorChangedRadioSetting -= _onOperator;
            _rig.AppInitiatedRadioSettingWritten -= _onApp;
            TransmitPowerReports.Reported -= _onReport;
            CheckPowerClaim.PowerRouteNoticed -= _onNoticed;
        }
    }

    private async Task<CheckPowerWriteAnswer> WritesAcceptedAsync(string name, Action writes, Radio? radio,
        Func<string?> ConnectionGone, CheckPowerClaim? claim)
    {
        var replies = RestoreWriteReplies.Open();
        var gate = StationConnect.QueuedWriteGate.Open(ConnectionGone);
        string? threw = null;
        claim?.BeginOwnWrites();
        try { writes(); }
        catch (Exception ex) { threw = ex.Message; }
        finally { claim?.EndOwnWrites(); gate.Dispose(); replies.Dispose(); }

        // A setter that threw has a put-back registered behind it all the same,
        // so the caller must hear "not accepted" and run it, never an exception.
        if (threw != null)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No("the power write threw: " + threw));
        if (ConnectionGone() is { } gone)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No(gone));
        if (!await DrainCommandQueueAsync(RestoreWriteWait).ConfigureAwait(false))
            return TraceCheckPower(name, CheckPowerWriteAnswer.No("the command queue did not reach the power write"));
        if (gate.Threw > 0)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No("the power write threw: " + gate.FirstThrow));
        if (gate.Refused > 0)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No(gate.FirstRefusal ?? "the power write was withheld"));
        if (gate.Ran == 0)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No("no power write went out"));
        // An "already set" answer counts only with the radio's own report of the
        // value (repair round three), judged by the claim that saw the reports.
        string? failure = await replies.FirstFailureAsync(RestoreWriteWait,
            claim == null ? null : claim.AlreadySetConfirmed).ConfigureAwait(false);
        if (failure != null)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No(failure));
        // Accepted on a connection that has since fallen is not a radio to key.
        if (ConnectionGone() != null)
            return TraceCheckPower(name, CheckPowerWriteAnswer.No("the connection fell while the radio was answering"));
        return TraceCheckPower(name, CheckPowerWriteAnswer.Yes);
    }

    private static CheckPowerWriteAnswer TraceCheckPower(string name, CheckPowerWriteAnswer answer)
    {
        Tracing.TraceLine("Check power " + name + ": " + (answer.Accepted
                ? "the radio accepted it"
                : "NOT accepted, so nothing keys: " + answer.NotAccepted),
            answer.Accepted ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);
        return answer;
    }
}
