#nullable enable
using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

/// <summary>
/// The transmit power the radio accepted for one Audio Check, held from the
/// check's own power write until the check's key goes out (#1444, repair round
/// two). The check keys only while this still stands: same radio, same command
/// connection, and nothing since has written or reported another transmit power.
/// Opaque outside <see cref="FlexBase"/>: the check only hands it back.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> A command's acknowledgement says the radio took the value; it says
/// nothing about later. Codex's fifth recheck started Test your microphone at 50,
/// let the radio accept the zero, held the tune reply, and turned Dummy Load off
/// from the Transmit menu, which wrote 50 again: the check then keyed after the
/// 50, on the strength of the earlier acceptance.
/// </para>
/// <para>
/// <b>Transmit (RF) power is bound by value and by report</b>, because it governs
/// the key the check makes (a transmit, never a tune). Repair round two left tune
/// power unbound; <b>repair round three binds every power ROUTE</b>, tune included,
/// as its brief rules: any command this client sends that sets transmit or tune
/// power, the power level ceiling, a band's powers or a transverter's drive, or
/// loads a global, transmit or microphone profile, breaks the claim when it is
/// SENT (<see cref="CommandGoingOut"/>), unless it writes the very value the check
/// holds (the check's own writes do). A profile load breaks it whatever it holds.
/// Tune is held by value against the tune the radio read when the claim opened,
/// or the check's own tune write.
/// </para>
/// <para>
/// <b>What breaks it</b>, from the moment the check's writes are made:
/// any transmit power write through <see cref="FlexBase.XmitPower"/> other than the
/// check's own (the operator's knob, the Transmit menu's Dummy Load, a restore, the
/// app's own writes), seen when the write is ASKED, before it is queued; a value
/// the radio reports, once the radio has accepted the check's write (before that,
/// a report of the old value is expected); and the radio or its command connection
/// changing. A write of the same value is harmless and does not break it.
/// </para>
/// <para>
/// <b>What it cannot see:</b> a change at the radio that the radio has not yet
/// reported when the key goes out (another client's change in flight, or a
/// command's side effect such as a band change restoring that band's power). A raw
/// power command this client sends is seen when it is sent (repair round three),
/// at the call sites that send one; FlexLib has no single place that sees every
/// command, and adding one would be a new vendor patch.
/// </para>
/// </remarks>
public sealed class CheckPowerClaim
{
    private readonly FlexBase _rig;
    private readonly object _gate = new();
    private int _collectingThread;
    private int? _rf;
    private bool _rfUnseen;
    // The tune power the claim holds (repair round three): the radio's reading when
    // it opened, or the check's own tune write.
    private int? _tune;
    private bool _armed;
    private string? _broken;
    // 0 open; 1 taken by the check's queued key, which closes it when it runs; 2 closed.
    private int _state;
    private readonly Action<string, string> _onAppWrite;
    private readonly Action<string> _onOperatorWrite;
    private readonly PropertyChangedEventHandler _onReport;
    private readonly Action<CommandConnection, TransmitPowerReports.Report> _onRadioReport;
    private readonly Action<CommandConnection, TransmitRouteReports.Report> _onRouteReport;
    // The last transport report before the claim opened (repair round four):
    // only later ones are the radio's word about this claim.
    private readonly long _reportMark;
    // The last transport report before the check's own transmit power command
    // was SENT (repair round five), or null before it is: a later report of a
    // different power breaks the claim whether or not it is armed yet, so a
    // power reported between the radio's acceptance and the claim's arming is
    // never lost (Codex's reply-to-claim sequence).
    private long? _rfSentMark;

    // ── The hold at the bytes (#1444, repair round fourteen, Route A) ──────
    //
    // MIGRATION.md item 35: every command line FlexLib writes is asked, under
    // the adapter's write gate, whether an Audio Check's hold refuses it
    // (FlexBase.CommandLineHoldRefusal). That question may read no lock, so
    // what it reads of a claim is published here as immutable snapshots: the
    // rules (_rules, rewritten under _gate at every change of what they read),
    // and the radio's slice and transverter rosters, copied out of FlexLib's
    // lists when they change.
    private HoldRules _rules = HoldRules.Empty;
    private Slice[]? _sliceRoster;
    private Xvtr[]? _xvtrRoster;
    private readonly object _rosterSync = new();
    private long _sliceRosterTaken, _sliceRosterShown, _xvtrRosterTaken, _xvtrRosterShown;
    private readonly Radio.SliceAddedEventHandler _onSliceAdded;
    private readonly Radio.SliceRemovedEventHandler _onSliceRemoved;
    private readonly Radio.XvtrAddedEventHandler _onXvtrAdded;
    private readonly Radio.XvtrRemovedEventHandler _onXvtrRemoved;
    private readonly PropertyChangedEventHandler _onSliceList;
    // The rosters' lifetime (repair round fifteen, Codex's eighteenth recheck,
    // blocking 2): their subscriptions last while ANY holder reads them, the
    // open claim or a check key of its that may still hold (s_lineKeys), and are
    // retired when the last one goes. Until round fifteen the claim's Close
    // unsubscribed them while its written key still held, and the roster read at
    // the bytes went stale for the rest of the key's life.
    private readonly object _rosterLife = new();
    private int _rosterHolders;

    internal Radio Radio { get; }
    internal object? Connection { get; }
    internal string Name { get; }

    /// <summary>The transmit power the check's writes asked for, or null when none was seen.</summary>
    internal int? Watts { get { lock (_gate) return _rfUnseen ? null : _rf; } }

    internal CheckPowerClaim(FlexBase rig, Radio radio, object? connection, string name)
    {
        _rig = rig;
        Radio = radio;
        Connection = connection;
        Name = name;
        _onAppWrite = (what, value) => OnWritten(what, value);
        _onOperatorWrite = what => OnWritten(what, null);
        _onReport = OnReport;
        _onRadioReport = OnRadioReport;
        _onRouteReport = OnRouteReport;
        // No tune baseline from FlexLib's cache (repair round five): it can be
        // stale, or an optimistic value a setter cached before the radio
        // answered, so a write equal to it proved nothing. The baseline is the
        // radio's own report off the transport (OnRadioReport) or the check's
        // own tune write; until one of them, any tune write breaks the claim.
        _tune = null;
        // The radio's own reports, off the transport (repair round four): the
        // hook is the one the interlock record already has; installed here too,
        // so a claim never opens on a radio nobody is listening to.
        InterlockReports.Watch(radio);
        // The hold's backstop reads the same reports (repair round eight).
        FlexBase.EnsureCheckHoldBackstop();
        // The hold at the bytes (repair round fourteen): the one question every
        // command line is asked, installed before any claim can hold; and what it
        // reads of this claim, published before the claim is seen as a holder.
        FlexBase.InstallCommandLineHold();
        _onSliceAdded = _ => RefreshSliceRoster();
        _onSliceRemoved = _ => RefreshSliceRoster();
        _onXvtrAdded = _ => RefreshXvtrRoster();
        // Round sixteen ended the drive book's word here, before the roster
        // dropped the transverter. That closed the window only for subscribers
        // after this one (Codex's twentieth recheck, blocking 2: the rig's own
        // XvtrRemoved handler runs first). Since repair round seventeen the word
        // ends at the lifetime boundary itself, in FlexLib's parse of the
        // removal (Radio.XvtrLifeEnding, MIGRATION.md item 35), and the object is
        // marked ended before it leaves the list (Xvtr.LifeEnded), so this
        // handler only refreshes the roster: one place ends the word.
        _onXvtrRemoved = _ => RefreshXvtrRoster();
        _onSliceList = (_, e) => { if (e.PropertyName == "SliceList") RefreshSliceRoster(); };
        radio.PropertyChanged += _onReport;
        // The open claim is the rosters' first holder (repair round fifteen):
        // subscribed before the first copy is taken, so no change is missed.
        AcquireRoster();
        lock (_gate) PublishRulesLocked();
        _reportMark = TransmitPowerReports.Sequence;
        lock (s_live)
        {
            s_live.Add(this);
            FlexBase.PublishCommandLineClaims(s_live.ToArray());
        }
        rig.AppInitiatedRadioSettingWritten += _onAppWrite;
        rig.OperatorChangedRadioSetting += _onOperatorWrite;
        TransmitPowerReports.Reported += _onRadioReport;
        TransmitRouteReports.Reported += _onRouteReport;
    }

    /// <summary>The writes the check makes on this thread from now until <see cref="EndOwnWrites"/> are its own: they set what the claim holds.</summary>
    internal void BeginOwnWrites() { lock (_gate) { _collectingThread = Environment.CurrentManagedThreadId; PublishRulesLocked(); } }

    internal void EndOwnWrites() { lock (_gate) { _collectingThread = 0; PublishRulesLocked(); } }

    /// <summary>For a power the check confirmed by a raw command, which no setter saw.</summary>
    internal void Hold(int watts) { lock (_gate) { _rf = watts; _rfUnseen = false; PublishRulesLocked(); } }

    /// <summary>
    /// The radio has accepted the check's power: from now its reports count.
    /// FlexLib's reading must already agree, unless the power was confirmed by a
    /// raw command FlexLib's cache never saw (<paramref name="readingMustAgree"/> false).
    /// The reading can only REFUSE here, never accept (repair round four): the
    /// acceptance is the radio's reply, or its report off the transport.
    /// </summary>
    internal void Arm(bool readingMustAgree)
    {
        lock (_gate)
        {
            if (_rfUnseen || _rf == null) { BreakLocked("the check's own transmit power write was not seen"); return; }
            if (readingMustAgree && Radio.RFPower != _rf)
            {
                BreakLocked("the radio's reading is transmit power " + Radio.RFPower.ToString(CultureInfo.InvariantCulture)
                    + ", not the " + _rf.Value.ToString(CultureInfo.InvariantCulture) + " it accepted for the check");
                return;
            }
            _armed = true;
        }
    }

    private void OnWritten(string what, string? value)
    {
        if (what == "TunePower") { OnTuneWritten(value); return; }
        if (what != "XmitPower") return;
        lock (_gate)
        {
            if (_state == 2) return;
            bool parsed = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int watts);
            if (_collectingThread != 0 && _collectingThread == Environment.CurrentManagedThreadId)
            {
                if (parsed) _rf = Math.Clamp(watts, 0, 100);
                else _rfUnseen = true;
                PublishRulesLocked();
                return;
            }
            if (parsed && _rf == Math.Clamp(watts, 0, 100) && !_rfUnseen) return;
            BreakLocked("transmit power was written " + (parsed ? "as " + value : "by the operator")
                + " after the check asked for its own");
        }
    }

    /// <summary>A tune power write, seen when it is asked (repair round three): the check's own sets what is held.</summary>
    private void OnTuneWritten(string? value)
    {
        lock (_gate)
        {
            if (_state == 2) return;
            bool parsed = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int watts);
            if (_collectingThread != 0 && _collectingThread == Environment.CurrentManagedThreadId)
            {
                _tune = parsed ? Math.Clamp(watts, 0, 100) : null;
                _tuneOwn = true;
                PublishRulesLocked();
                return;
            }
            if (parsed && _tune == Math.Clamp(watts, 0, 100)) return;
            BreakLocked("tune power was written " + (parsed ? "as " + value : "by the operator")
                + " after the check asked for its power");
        }
    }

    // ── Every power route, seen when it is SENT (repair round three) ─────────

    private static readonly System.Collections.Generic.List<CheckPowerClaim> s_live = new();

    /// <summary>
    /// An open claim of a check on <paramref name="radio"/> (of
    /// <paramref name="rig"/>, or of any rig when null) and
    /// <paramref name="connection"/>, or null (#1444, repair round seven): the
    /// check is starting its transmitter or holds it, so no tune carrier
    /// starts (<see cref="FlexBase.CheckHoldingTransmitterWhy"/>). A claim is
    /// open from its opening until it is released or closed by its key's run.
    /// </summary>
    internal static CheckPowerClaim? OpenOn(Radio radio, FlexBase? rig, object connection)
    {
        lock (s_live)
            return s_live.Find(c => ReferenceEquals(c.Radio, radio) && (rig == null || ReferenceEquals(c._rig, rig))
                                    && ReferenceEquals(c.Connection, connection) && Volatile.Read(ref c._state) != 2);
    }

    /// <summary>The rig whose check this claim is.</summary>
    internal FlexBase Rig => _rig;

    /// <summary>
    /// A command that may change transmit or tune power is about to be handed to
    /// <paramref name="radio"/>'s transport (#1444, repair round three): every live
    /// claim on that radio breaks unless the command writes exactly what it holds.
    /// Called at each place this client sends one (the raw reply-bearing send, the
    /// take's raw restores, FlexLib's power, profile and transverter setters), on
    /// whatever thread sends it, immediately before the send. Never throws.
    /// </summary>
    /// <param name="route">Where the command is sent from, for the trace.</param>
    /// <param name="whateverItWrites">True for a route that is never the check's
    /// own and breaks a claim whatever value it writes (a take's restore).</param>
    /// <remarks>
    /// <paramref name="command"/> must be the command exactly as it is sent
    /// (#1444, repair round four): a route whose notice is not the sent string
    /// itself goes through a typed route instead
    /// (<see cref="FlexBase.SendReplyCommandNoticed"/>, <c>LoadProfileOnRadio</c>,
    /// <see cref="TransverterDriveGoingOut"/>), and
    /// <c>Radios.Tests.CheckPowerNoticeShapeTests</c> holds every call site to
    /// the command its path really writes.
    /// </remarks>
    /// <returns>Null when the command may go; otherwise why it must not, because
    /// an Audio Check holds the transmitter and the command would raise its power
    /// or move its route (#1444, repair round eight,
    /// <see cref="FlexBase.CheckHoldRefusalOn"/>). The caller then sends nothing.</returns>
    internal static string? CommandGoingOut(Radio? radio, string? command, string route, bool whateverItWrites = false) =>
        Notice(radio, command, null, route, whateverItWrites);

    /// <summary>
    /// A transverter's drive is about to be sent through FlexLib's setter
    /// (#1444, repair round four): a drive change is a power change, and breaks
    /// every check's power claim on <paramref name="radio"/>. Typed, so it
    /// cannot be mistyped: the change is <see cref="PowerRoute.TransverterDrive"/>
    /// whatever the text; the text is FlexLib's own shape
    /// (<see cref="PowerRoute.TransverterDriveCommand"/>), for the trace.
    /// </summary>
    internal static string? TransverterDriveGoingOut(Radio? radio, int index, double dbm, string route) =>
        Notice(radio, PowerRoute.TransverterDriveCommand(index, dbm), PowerRoute.TransverterDriveTo(index, dbm), route, false);

    /// <summary>
    /// A slice's transmit antenna is about to be sent through FlexLib's setter
    /// (#1444, repair round five): it moves the transmit route, so it breaks
    /// every check's power claim on <paramref name="radio"/> that holds a
    /// different route on that slice. Typed, like the drive's; the text is
    /// FlexLib's own shape (<see cref="PowerRoute.TransmitAntennaCommand"/>).
    /// </summary>
    internal static string? TransmitAntennaGoingOut(Radio? radio, int index, string? antenna, string route)
    {
        if (antenna == null) return null;
        return Notice(radio, PowerRoute.TransmitAntennaCommand(index, antenna),
            new PowerRoute.Change(null, null, null, index, antenna, null), route, false);
    }

    /// <summary>
    /// A slice's transmit DESIGNATION is about to be sent (#1444, repair round
    /// six): <c>slice set N tx=0|1</c>, through FlexLib's
    /// <c>Slice.IsTransmitSlice</c> setter, which caches only the slice it is
    /// set on and leaves the old transmit slice's flag true until the radio
    /// reports. A designation moved to another slice, or taken off the claim's
    /// slice, moves the transmit route, so it breaks every claim on
    /// <paramref name="radio"/> that holds one. Typed; the text is FlexLib's
    /// own shape (<see cref="PowerRoute.TransmitSliceCommand"/>).
    /// </summary>
    internal static string? TransmitSliceGoingOut(Radio? radio, int index, bool transmit, string route) =>
        Notice(radio, PowerRoute.TransmitSliceCommand(index, transmit),
            new PowerRoute.Change(null, null, null, index, null, transmit), route, false);

    /// <summary>
    /// A slice is about to be removed (#1444, repair round six): <c>slice remove
    /// N</c>, as FlexLib's <c>Slice.Close</c> sends it. Removing the claim's
    /// slice ends its route, so it breaks every claim on <paramref name="radio"/>
    /// whose route is on that slice. Typed, like the designation's.
    /// </summary>
    internal static string? SliceRemovalGoingOut(Radio? radio, int index, string route) =>
        Notice(radio, PowerRoute.SliceRemoveCommand(index),
            new PowerRoute.Change(null, null, null, index, null, null, RouteRemoved: true), route, false);

    /// <summary>
    /// For tests only (#1444, repair round four): each power notice as it is
    /// given, with the radio, the command and its classification (null when
    /// the command is not a power route), so a test can hold it to the command
    /// the path really writes. Never set in production.
    /// </summary>
    internal static Action<Radio, string, PowerRoute.Change?>? NoticeSeen;

    /// <summary>
    /// A power route this client is about to send to a radio, noticed at its
    /// send (#1444, repair round seven), with its classified change and whether
    /// its route counts whatever it writes. S4's watch between the zero's two
    /// tries reads it: every noticed write counts as a change there except a
    /// setter's own transmit power of 0 and nothing else, which is the zero
    /// itself.
    /// </summary>
    internal static event Action<Radio, string, PowerRoute.Change, bool>? PowerRouteNoticed;

    private static string? Notice(Radio? radio, string? command, PowerRoute.Change? typed, string route, bool whateverItWrites)
    {
        if (radio == null || string.IsNullOrWhiteSpace(command)) return null;
        try
        {
            // A transmit slice's tune is read against the radio (repair round
            // nine): it is a power change only when it leaves the band.
            var change = typed ?? PowerRoute.Classify(command) ?? PowerRoute.TransmitSliceTuneOn(radio, command);
            NoticeSeen?.Invoke(radio, command.Trim(), change);
            if (change == null) return null;
            // The hold for the check's key's whole life (#1444, repair round
            // eight): a command that would raise the power or move the route an
            // Audio Check holds the transmitter on is not sent at all, so no claim
            // and no watch is told of it: nothing changed.
            if (FlexBase.CheckHoldRefusalOn(radio, null, change.Value, whateverItWrites, route + ": " + command.Trim()) is { } held)
                return held;
            try { PowerRouteNoticed?.Invoke(radio, command.Trim(), change.Value, whateverItWrites); } catch { }
            CheckPowerClaim[] live;
            lock (s_live) live = s_live.FindAll(c => ReferenceEquals(c.Radio, radio)).ToArray();
            foreach (var claim in live) claim.OnCommandGoingOut(change.Value, command.Trim(), route, whateverItWrites);
            return null;
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("Check power: a power route's notice threw: " + ex.Message, System.Diagnostics.TraceLevel.Error);
            return null;
        }
    }

    // ── The hold for the check's key's whole life (#1444, repair round eight) ──

    /// <summary>
    /// Every claim of a check on <paramref name="radio"/> (of <paramref name="rig"/>,
    /// or of any rig when null) and <paramref name="connection"/> that is still
    /// open (repair round eight): the claims that hold the transmitter before
    /// their key's run.
    /// </summary>
    internal static CheckPowerClaim[] AllOpenOn(Radio radio, FlexBase? rig, object connection)
    {
        lock (s_live)
            return s_live.FindAll(c => ReferenceEquals(c.Radio, radio) && (rig == null || ReferenceEquals(c._rig, rig))
                                       && ReferenceEquals(c.Connection, connection) && Volatile.Read(ref c._state) != 2).ToArray();
    }

    /// <summary>True while some live claim on <paramref name="radio"/> is making its check's own writes on this thread.</summary>
    internal static bool OwnWritesOnThisThreadOn(Radio radio) => OwnWriterOnThisThreadOn(radio) != null;

    /// <summary>
    /// The claim whose check is making its own writes on this thread, or null
    /// (repair round fourteen): a queued own write carries it to the bytes as
    /// its authority (<see cref="CommandWriteAuthority"/>), where the line's
    /// admission passes that holder's own write.
    /// </summary>
    internal static CheckPowerClaim? OwnWriterOnThisThreadOn(Radio radio)
    {
        CheckPowerClaim[] live;
        lock (s_live) live = s_live.FindAll(c => ReferenceEquals(c.Radio, radio)).ToArray();
        foreach (var claim in live)
            if (claim.OwnWritesOnThisThread) return claim;
        return null;
    }

    /// <summary>True while this thread is making this claim's check's own writes (<see cref="BeginOwnWrites"/>).</summary>
    internal bool OwnWritesOnThisThread
    {
        get { lock (_gate) return _collectingThread != 0 && _collectingThread == Environment.CurrentManagedThreadId; }
    }

    // The settings that keep the check's promise, once Promise has been asked:
    // what a write may still go up to while the check holds the transmitter.
    private AudioCheckPowerSettings? _promiseSettings;

    /// <summary>
    /// Why <paramref name="change"/> must not go out while this claim's check
    /// holds the transmitter (#1444, repair round eight), or null when it may:
    /// it would raise the transmit power above what the check holds and above
    /// the promise, raise the tune power above what the claim holds, change a
    /// power whatever it writes (a profile load, a band's power, the power
    /// level ceiling, a transverter's drive, a take's restore), change the
    /// transmit antenna or the transmit slice designation, or remove the slice
    /// the check's route is on. A write that lowers a power, or keeps it at or
    /// under the promise, may go. The check's own writes on this thread always
    /// may. Asked of every claim that holds, by
    /// <see cref="FlexBase.CheckHoldRefusalOn"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Tune power: only the check's own.</b> Every tune power the check did
    /// not write is refused, lower ones included (the brief's rule): only a
    /// write of the very tune power the claim holds goes. The operator's Dummy
    /// Load engage writes tune power 0 beside transmit power 0, so the engage is
    /// asked as a whole first (<see cref="FlexBase.DummyLoadMode"/>) and never
    /// left half applied.
    /// </para>
    /// <para>
    /// <b>A transmit antenna or designation, whatever it writes.</b> Only a
    /// write of the very route the claim holds (the check's own route write,
    /// and an arrangement asking for it again) goes.
    /// </para>
    /// </remarks>
    internal string? HoldRefusal(PowerRoute.Change change, bool whateverItWrites)
    {
        lock (_gate)
        {
            // The one rule body, on the rules as published (repair round
            // fourteen): the same snapshot the question at the bytes reads.
            double? drive = change.Drive is double && change.DriveIndex is int xvtr ? DriveInForce(xvtr) : null;
            return RefusalBy(_rules, change, whateverItWrites, Environment.CurrentManagedThreadId, drive);
        }
    }

    /// <summary>
    /// <see cref="HoldRefusal"/>'s question asked AT THE BYTES (#1444, repair
    /// round fourteen, MIGRATION.md item 35): under the transport's write gate,
    /// of a line about to be written on <paramref name="connection"/> by
    /// <paramref name="senderThread"/>. Reads only published snapshots: the
    /// rules, the transverter roster and the connection's drive evidence. No
    /// lock, no I/O, no callback. A route that changes the power whatever it
    /// writes is judged here by its value; it was refused at its notice.
    /// </summary>
    internal string? RefusalAtTheBytes(PowerRoute.Change change, int senderThread, CommandConnection connection) =>
        RefusalAtTheBytes(change, senderThread, connection, 0);

    /// <summary>
    /// <see cref="RefusalAtTheBytes(PowerRoute.Change, int, CommandConnection)"/>
    /// for a line whose own drive was recorded as <paramref name="ownDrive"/>
    /// before its bytes (repair round sixteen, Codex's nineteenth recheck): that
    /// record is never evidence for the line itself (0 for a line with none).
    /// </summary>
    internal string? RefusalAtTheBytes(PowerRoute.Change change, int senderThread, CommandConnection connection, long ownDrive)
    {
        double? drive = change.Drive is double && change.DriveIndex is int xvtr ? DriveAtTheBytes(xvtr, connection, ownDrive) : null;
        return RefusalBy(Volatile.Read(ref _rules), change, false, senderThread, drive);
    }

    /// <summary>True from the claim's opening until it is released or closed by its key's run.</summary>
    internal bool IsOpen => Volatile.Read(ref _state) != 2;

    /// <summary>
    /// What <see cref="HoldRefusal"/> reads of a claim, as one immutable value
    /// (#1444, repair round fourteen): rewritten under <see cref="_gate"/> by
    /// <see cref="PublishRulesLocked"/> at every change of what it reads, and
    /// read without a lock at the bytes.
    /// </summary>
    /// <remarks>
    /// <c>RouteObject</c> (repair round seventeen): the slice object the route
    /// is on. <c>RouteSlice</c> is its index, and an index outlives its
    /// object: once FlexLib has ended that object's life
    /// (<see cref="Slice.LifeEnded"/>), a command to the index is no longer
    /// the check's route, whatever is created there next.
    /// </remarks>
    internal sealed record HoldRules(int CollectingThread, int? Rf, bool RfUnseen, int? Tune,
        AudioCheckPowerSettings? Promise, int? RouteSlice, string? RouteAnt, Slice? RouteObject = null)
    {
        internal static readonly HoldRules Empty = new(0, null, false, null, null, null, null);
    }

    /// <summary>The rules as now published (for tests).</summary>
    internal HoldRules Rules => Volatile.Read(ref _rules);

    /// <summary>Publish what the hold reads of this claim. Call holding <see cref="_gate"/>, after every change to it.</summary>
    private void PublishRulesLocked() =>
        Volatile.Write(ref _rules, new HoldRules(_collectingThread, _rf, _rfUnseen, _tune, _promiseSettings,
            _routeSlice != null && _routeAnt != null ? _routeSlice.Index : null, _routeSlice != null ? _routeAnt : null,
            _routeSlice != null && _routeAnt != null ? _routeSlice : null));

    /// <summary>
    /// The one body of the hold's rules (#1444, repair rounds eight to
    /// fourteen), asked by <see cref="HoldRefusal"/> at a notice or a queued run
    /// and by <see cref="RefusalAtTheBytes"/> under the write gate.
    /// <paramref name="drive"/> is the drive in force on the change's
    /// transverter, read by whichever asks.
    /// </summary>
    private static string? RefusalBy(HoldRules r, PowerRoute.Change change, bool whateverItWrites, int senderThread, double? drive)
    {
        if (r.CollectingThread != 0 && r.CollectingThread == senderThread) return null;
        if (whateverItWrites) return "a route that changes the power whatever it writes";
        // A transverter's drive with its direction (repair round nine,
        // Codex's twelfth recheck, blocking 3): at or under the drive in force
        // on that transverter it goes; above it, or with no drive known, it is
        // refused as before.
        if (change.Drive is double asked && change.DriveIndex is int)
        {
            if (drive is double inForce && asked <= inForce + 0.005) return null;
            return "a transverter's drive raised to " + asked.ToString("0.00", CultureInfo.InvariantCulture) + " dBm"
                + (drive is double n ? ", above its drive now (" + n.ToString("0.00", CultureInfo.InvariantCulture) + " dBm)"
                                     : ", and its drive now is not known");
        }
        if (change.Other != null) return change.Other;
        if (change.RouteSlice is int slice)
        {
            // The route's object still alive (repair round seventeen): the index
            // alone outlives the slice, and a route on a slice FlexLib has ended
            // is no longer the check's to re-assert or keep.
            bool sameSlice = r.RouteSlice is int routed && slice == routed && r.RouteObject is not { LifeEnded: true };
            string where = " on slice " + slice.ToString(CultureInfo.InvariantCulture);
            if (change.RouteRemoved)
                return sameSlice ? "removing the slice the check's transmit route is on" + where : null;
            if (change.RouteAnt != null && !(sameSlice && string.Equals(change.RouteAnt, r.RouteAnt, StringComparison.Ordinal)))
                return "a transmit antenna change to " + change.RouteAnt + where;
            if (change.RouteTransmit != null && !(sameSlice && change.RouteTransmit == true))
                return "a transmit slice designation" + where;
            return null;
        }
        if (change.Rf is int rf && !RfKeeps(r, rf))
            return "transmit power " + rf.ToString(CultureInfo.InvariantCulture) + ", above the check's "
                + (r.RfUnseen || r.Rf == null ? "unknown power" : "setting " + r.Rf.Value.ToString(CultureInfo.InvariantCulture))
                + (r.Promise is { } p ? " and its promise (" + p + ")" : "");
        // Tune power with its direction (repair round nine, blocking 3): 0, or
        // at or under the tune power the claim holds, goes; above it, or
        // with none held, it is refused. Round eight refused every tune power
        // the check did not write, lower ones included.
        if (change.Tune is int tune && !(tune == 0 || (r.Tune is int heldTune && tune <= heldTune)))
            return "tune power " + tune.ToString(CultureInfo.InvariantCulture) + ", above the tune power the check holds ("
                + (r.Tune is int t ? t.ToString(CultureInfo.InvariantCulture) : "none known") + ")";
        return null;
    }

    /// <summary>
    /// <see cref="DriveInForce"/> at the bytes (repair round fourteen): the
    /// transverter from the published roster, never FlexLib's locked list, and
    /// the evidence of <paramref name="connection"/>, the line's own, without
    /// the line's own record <paramref name="ownDrive"/> (repair round sixteen).
    /// Null when nothing authorises a drive there.
    /// </summary>
    private double? DriveAtTheBytes(int index, CommandConnection connection, long ownDrive) =>
        DriveFromRoster(index, connection, ownDrive);

    /// <summary>
    /// For tests: the drive the question at the bytes reads for transverter
    /// <paramref name="index"/>, for a line whose own record is
    /// <paramref name="ownDrive"/> (repair round sixteen).
    /// </summary>
    internal double? DriveAtTheBytesForTests(int index, CommandConnection connection, long ownDrive) =>
        DriveAtTheBytes(index, connection, ownDrive);

    /// <summary>
    /// The drive in force on transverter <paramref name="index"/>, for BOTH
    /// readers (repair round fifteen): the setter's and the run's
    /// <see cref="DriveInForce"/> and the question at the bytes, so they can
    /// never disagree about whether a transverter exists. The lower of
    /// FlexLib's cache, read from the published roster's transverter, and the
    /// evidence of <paramref name="connection"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An index absent from the roster</b> (or a roster that could not be
    /// read) is judged by the radio's settled word on the CURRENT object at
    /// that index only (repair round sixteen, Codex's nineteenth recheck):
    /// its last status since the last object there was removed, or a drive of
    /// ours recorded since then that its reply accepted, lowered by every
    /// other drive of ours still pending. With no such word, every drive is
    /// refused while held, a lowering included: there is nothing on the air
    /// to lower. Round fifteen judged it by the connection's evidence alone,
    /// read by index, so a removed transverter's +5 authorised a +2 to an
    /// index with no transverter, and a recorded drive's own pending entry,
    /// written before its bytes, was the only bound those bytes saw.
    /// </para>
    /// <para>
    /// <b>A line's own record is never evidence for it</b> (round sixteen):
    /// <paramref name="ownDrive"/>, the token its recorded send handed to
    /// it, is left out of every bound here. Other pending drives still lower
    /// the bound. For a transverter the roster holds this changes no answer
    /// (the line's own value is the value asked, and the rule is "at or
    /// under"); it is what keeps a pending entry from ever standing in for
    /// the radio's word.
    /// </para>
    /// </remarks>
    private double? DriveFromRoster(int index, object? connection, long ownDrive = 0)
    {
        double? cache = null;
        bool ended = false;
        var roster = Volatile.Read(ref _xvtrRoster);
        if (roster != null)
            foreach (var x in roster)
            {
                // A transverter FlexLib has ended (repair round seventeen) is not
                // in force, though this copy may still hold it: FlexLib marks it
                // the moment it parses the removal, before it leaves the list and
                // before any XvtrRemoved subscriber runs, and ends the drive
                // book's word on its index next (Radio.XvtrLifeEnding). Until the
                // copy drops it the index is unknown: neither the dead object's
                // cache nor the book (whose word may not have ended yet) is read.
                if (x == null || x.Index != index) continue;
                if (x.LifeEnded) { ended = true; continue; }
                double read = x.MaxPower;
                if (x.LifeEnded) { ended = true; continue; }
                cache = read;
                break;
            }
        var book = TransverterDriveEvidence.On(connection);
        if (cache is not double inForce) return ended ? null : book.SettledBound(index, ownDrive);
        if (book.Bound(index, ownDrive) is double low && low < inForce) inForce = low;
        return inForce;
    }

    /// <summary>
    /// A <c>slice tune N F</c> line read at the bytes (repair round fourteen):
    /// <see cref="PowerRoute.TransmitSliceTuneOn"/>'s reading, with the slice
    /// from the published roster and the evidence of the line's own
    /// <paramref name="connection"/>. A line that reads as a slice tune and does
    /// not parse, or a roster that could not be read, is refused while held.
    /// </summary>
    internal PowerRoute.Change? TransmitSliceTuneAtTheBytes(string command, CommandConnection connection)
    {
        if (!SliceTuneEvidence.ParseTune(command, out int index, out double mhz))
            return command.StartsWith("slice tune ", StringComparison.OrdinalIgnoreCase)
                ? PowerRoute.TransmitSliceToAnotherBand : null;
        var roster = Volatile.Read(ref _sliceRoster);
        if (roster == null) return PowerRoute.TransmitSliceToAnotherBand;
        foreach (var slice in roster)
        {
            // A slice FlexLib has ended (repair round seventeen): the copy may
            // still hold it, and its index is then judged as one it does not.
            if (slice == null || slice.Index != index || slice.LifeEnded) continue;
            // Read only a settled status (repair round seventeen, Codex's
            // twentieth recheck, blocking 1): FlexLib publishes a new slice
            // ("SliceList") before its first status is applied, with its
            // defaults (receive, 0 MHz), and applies any status key by key. A
            // slice with no full status yet, or one in the middle of a status, is
            // unknown, so its tune is refused while held, as for an index FlexLib
            // does not hold. Lock-free: a sequence read before and after.
            // Only what the radio has positively reported (repair round
            // eighteen, Codex's twenty-first recheck): its designation, and for
            // a transmit slice its frequency too. A field the radio has not
            // reported holds FlexLib's default (receive, 0 MHz), which is not
            // the radio's word, and the radio's first line for a slice is often
            // partial.
            if (!SettledRead(slice, SliceReported.Designation,
                    s => !s.IsTransmitSlice
                         || (s.Reported & SliceReported.Frequency) != 0 && FlexBase.TransmitSliceTuneStaysInBandOn(s, mhz, connection),
                    out bool goes))
                return PowerRoute.TransmitSliceToAnotherBand;
            return goes ? null : PowerRoute.TransmitSliceToAnotherBand;
        }
        // A slice index absent from the roster (repair round fifteen, Codex's
        // eighteenth recheck): the roster may not have seen it added yet, and
        // its designation and band are then unknown, so its tune is refused
        // while held rather than passed. Until round fifteen it passed.
        return PowerRoute.TransmitSliceToAnotherBand;
    }

    /// <summary>
    /// Read <paramref name="slice"/> as the radio's word (#1444, repair round
    /// seventeen, MIGRATION.md item 35): only when no status is being applied
    /// to it, its first full status has been applied and its life has not
    /// ended, and only if none of that changed while <paramref name="read"/>
    /// ran, so the reading is one coherent status. False when the slice is
    /// unknown now, which the callers refuse while held. Lock-free: a sequence
    /// read before and after, retried a few times without yielding or waiting
    /// (a status the parser is applying on another thread is microseconds; one
    /// being applied on this thread, by a subscriber inside it, never finishes
    /// here, and is refused).
    /// </summary>
    /// <remarks>
    /// Repair round eighteen (Codex's twenty-first recheck): a settled status
    /// is not enough. Every field the hold reads must also be one the radio
    /// has positively reported in this object's life
    /// (<see cref="Slice.Reported"/>); <paramref name="needed"/> names them,
    /// and a field the reading reads only on some branch (a transmit slice's
    /// frequency, another transmit slice's owner) is tested inside
    /// <paramref name="read"/> against the same settled
    /// <see cref="Slice.Reported"/>. The designation is always needed: every
    /// question the hold asks of a slice starts from it, so the overload with
    /// no <paramref name="needed"/> asks for it.
    /// </remarks>
    internal static bool SettledRead<T>(Slice slice, Func<Slice, T> read, out T value) =>
        SettledRead(slice, SliceReported.Designation, read, out value);

    /// <summary><see cref="SettledRead{T}(Slice, Func{Slice, T}, out T)"/>, needing every field in <paramref name="needed"/> to be the radio's reported word.</summary>
    internal static bool SettledRead<T>(Slice slice, SliceReported needed, Func<Slice, T> read, out T value)
    {
        needed |= SliceReported.Designation;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (attempt > 0) Thread.SpinWait(32);
            if (StatusSettled(slice) is not int seq)
            {
                if (slice.LifeEnded || slice.FirstStatusPending && !slice.StatusBeingApplied) break;
                continue;
            }
            // A field the radio has not reported is unknown however settled the
            // object is: its value is FlexLib's default, or an optimistic cache.
            // The evidence changes only inside a status, so this is the same
            // settled status the reading below sees.
            bool known = (slice.Reported & needed) == needed;
            value = known ? read(slice) : default!;
            if (!StatusUnchanged(slice, seq)) continue;
            return known;
        }
        value = default!;
        return false;
    }

    /// <summary>
    /// The status sequence of <paramref name="slice"/> when what FlexLib holds
    /// of it may be read as the radio's word: no status being applied, its
    /// first full status applied (<see cref="Slice.FirstStatusPending"/> false)
    /// and its life not ended. Null when it is unknown now. Pair it with
    /// <see cref="StatusUnchanged"/> after the reading; <see cref="SettledRead"/>
    /// does both.
    /// </summary>
    internal static int? StatusSettled(Slice slice)
    {
        int seq = slice.StatusSequence;
        if ((seq & 1) != 0 || slice.StatusBeingApplied || slice.FirstStatusPending || slice.LifeEnded) return null;
        return seq;
    }

    /// <summary>
    /// After reading <paramref name="slice"/> under <see cref="StatusSettled"/>'s
    /// <paramref name="seq"/>: true when no status began or finished meanwhile
    /// and its life has not ended, so the reading was one coherent status.
    /// </summary>
    internal static bool StatusUnchanged(Slice slice, int seq)
    {
        Interlocked.MemoryBarrier();
        return slice.StatusSequence == seq && !slice.StatusBeingApplied && !slice.LifeEnded;
    }

    private static readonly System.Reflection.FieldInfo? s_xvtrsField =
        typeof(Radio).GetField("_xvtrs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>For tests: whether FlexLib's transverter list can be read (a FlexLib upgrade that renamed it fails a test).</summary>
    internal static bool XvtrRosterReadable => s_xvtrsField != null;

    /// <summary>
    /// Copy FlexLib's slice list into the published roster (repair round
    /// fourteen). The copy and its turn are taken under the list's own lock, and
    /// only a later copy replaces an earlier one, so the roster never goes back
    /// to an older list; no lock of ours is held while the list's is taken.
    /// </summary>
    private void RefreshSliceRoster()
    {
        Slice[]? copy = null;
        long turn;
        var list = FlexBase.SliceRosterOf(Radio);
        if (list == null) turn = Interlocked.Increment(ref _sliceRosterTaken);
        else lock (list) { turn = ++_sliceRosterTaken; copy = list.ToArray(); }
        lock (_rosterSync)
        {
            if (turn <= _sliceRosterShown) return;
            _sliceRosterShown = turn;
            Volatile.Write(ref _sliceRoster, copy);
        }
    }

    /// <summary>The transverter roster's copy, as <see cref="RefreshSliceRoster"/>'s.</summary>
    private void RefreshXvtrRoster()
    {
        Xvtr[]? copy = null;
        long turn;
        System.Collections.Generic.List<Xvtr>? list;
        try { list = s_xvtrsField?.GetValue(Radio) as System.Collections.Generic.List<Xvtr>; }
        catch { list = null; }
        if (list == null) turn = Interlocked.Increment(ref _xvtrRosterTaken);
        else lock (list) { turn = ++_xvtrRosterTaken; copy = list.ToArray(); }
        lock (_rosterSync)
        {
            if (turn <= _xvtrRosterShown) return;
            _xvtrRosterShown = turn;
            Volatile.Write(ref _xvtrRoster, copy);
        }
    }

    /// <summary>
    /// The drive the hold judges a transverter drive change against, in dBm, on
    /// transverter <paramref name="index"/> of this claim's radio, or null when
    /// nothing is known of its drive (repair rounds nine to eleven). Since
    /// round fifteen it is <see cref="DriveFromRoster"/>, the reading the
    /// question at the bytes makes, so the setter and the bytes agree about
    /// whether a transverter exists; it no longer asks FlexLib's locked list.
    /// </summary>
    /// <remarks>
    /// The LOWEST of FlexLib's <c>Xvtr.MaxPower</c> and the connection's
    /// evidence (<see cref="TransverterDriveEvidence"/>, repair round eleven,
    /// Codex's fourteenth recheck, blocking 1). FlexLib's cache alone is not
    /// evidence of the drive in force: its setter caches before it sends, a
    /// raw <c>xvtr set N max_power=</c> answered by a reply with no status never
    /// reaches it, and an older report can put it back over a lowering of ours.
    /// Round ten kept the evidence in the claim, from the claim's opening, so
    /// a drive of ours written before the claim opened was not seen; the
    /// evidence now lives on the connection, from the write until the radio
    /// resolves it or the connection changes. Taking the lower refuses more,
    /// never less.
    /// <para>
    /// Kept as the lower of the two in repair round thirteen, now that the
    /// typed road's cache follows the radio's acknowledged word whatever is
    /// pending (Codex's sixteenth recheck, blocking 1: the stale cache, not
    /// this minimum, refused the genuine lowering). The cache can still differ
    /// from the book: a raw drive (the Loopback arrangement's, a put-back)
    /// leaves it where it was, and FlexLib's parser moves it a moment before
    /// the evidence hears the same status. In both the lower is the
    /// conservative reading, and the book alone carries what is pending.
    /// </para>
    /// </remarks>
    private double? DriveInForce(int index) =>
        // The one reading both ask (repair round fifteen): the published roster
        // and the connection's evidence (repair round eleven), lock-free.
        DriveFromRoster(index, Connection);

    /// <summary>A transmit power setting that lowers what the check holds, or keeps it at or under the promise.</summary>
    private static bool RfKeeps(HoldRules r, int rf) =>
        rf == 0
        || (!r.RfUnseen && r.Rf is int held && rf <= held)
        || (r.Promise is { IsEmpty: false } p && rf <= p.Max);

    /// <summary>
    /// The backstop's question of a transmit report, while this claim's check
    /// holds the transmitter (#1444, repair round eight): why the radio's own
    /// report breaks the promise, or null. Only a transmit power ABOVE the
    /// promise (or, before a promise is held, above what the check holds); a
    /// report at or under it does nothing.
    /// </summary>
    internal string? BackstopPowerRefusal(TransmitPowerReports.Report report)
    {
        if (report.Rf is not int rf) return null;
        lock (_gate)
        {
            int? ceiling = _promiseSettings is { IsEmpty: false } p ? p.Max : (_rfUnseen ? null : _rf);
            if (ceiling is not int top || rf <= top) return null;
            return "the radio reported transmit power " + rf.ToString(CultureInfo.InvariantCulture)
                + ", above the check's " + (_promiseSettings is { } q ? "promise (" + q + ")" : "setting " + top.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// The backstop's question of a slice report, while this claim's check holds
    /// the transmitter (#1444, repair round eight): why the radio's own report
    /// moves the route that gives the check's setting its meaning, or null. The
    /// same reading as <see cref="OnRouteReport"/>'s; only a claim that holds a
    /// route can have one moved (a claim on the amplifier's scale is already
    /// bounded by that scale's maximum, whatever the antenna).
    /// </summary>
    internal string? BackstopRouteRefusal(TransmitRouteReports.Report report)
    {
        lock (_gate) return RouteReportBreaksLocked(report, afterAcceptanceOnly: true);
    }

    private void OnCommandGoingOut(PowerRoute.Change change, string command, string route, bool whateverItWrites)
    {
        lock (_gate)
        {
            if (_state == 2) return;
            if (change.RouteSlice is int slice)
            {
                // A transmit route command (repair round five): it changes what
                // a setting MEANS, never the setting, so it matters only to a
                // claim that holds a route. A claim on the amplifier's scale is
                // already bounded by that scale's maximum, whatever the antenna.
                if (_routeAnt == null || _routeSlice == null) return;
                bool sameSlice = slice == _routeSlice.Index;
                bool moves = whateverItWrites
                    || (sameSlice && change.RouteRemoved)
                    || (sameSlice && change.RouteAnt != null && !string.Equals(change.RouteAnt, _routeAnt, StringComparison.Ordinal))
                    || (sameSlice && change.RouteTransmit == false)
                    || (!sameSlice && change.RouteTransmit == true);
                if (!moves) return;
                BreakLocked("'" + command + "' was sent (" + route + "), which moves the transmit route the check holds ("
                    + _routeAnt + " on slice " + _routeSlice.Index.ToString(CultureInfo.InvariantCulture) + ")");
                return;
            }
            if (!whateverItWrites && change.Other == null)
            {
                bool rfHeld = change.Rf == null || (!_rfUnseen && _rf == change.Rf);
                bool tuneHeld = change.Tune == null || _tune == change.Tune;
                if (rfHeld && tuneHeld)
                {
                    // The held transmit power going out (repair round five): the
                    // report sequence is marked at the send, so a different power
                    // the radio reports from here breaks the claim even before it
                    // is armed. See _rfSentMark.
                    if (change.Rf != null) _rfSentMark = TransmitPowerReports.Sequence;
                    return;
                }
            }
            BreakLocked("'" + command + "' was sent (" + route + ") after the check asked for its power");
        }
    }

    /// <summary>
    /// A raw transmit power command of the check's own, <paramref name="setting"/>,
    /// is about to be handed to the transport (#1444, repair round five): the
    /// claim holds it, and marks the report sequence at the send, so any later
    /// report of a different power breaks the claim even before it is armed.
    /// For a raw write no setter saw (the off-air take's 1 W).
    /// </summary>
    internal void OwnPowerSent(int setting)
    {
        lock (_gate)
        {
            if (_state == 2) return;
            _rf = Math.Clamp(setting, 0, 100);
            _rfUnseen = false;
            _rfSentMark = TransmitPowerReports.Sequence;
            PublishRulesLocked();
        }
    }

    /// <summary>
    /// The radio's answer 0x50000043 to a power write (#1444, repair round
    /// three). FlexLib's error table does not name it, and it has been seen both
    /// for a repeated, unchanged <c>transmit set rfpower=0</c> on an 8600
    /// (2026-11-06, the status confirming 0 arriving just before the answer) and
    /// for a refused key request (AetherSDR's notes), so the code alone is never
    /// read as "already set".
    /// </summary>
    internal const uint AlreadySetAnswer = 0x50000043;

    /// <summary>
    /// True when the radio's answer to the check's own power write
    /// <paramref name="command"/> may count as accepted although it is not
    /// success (repair round three): only the code
    /// <see cref="AlreadySetAnswer"/>, and only when the radio's own report since
    /// the claim opened says the very value the command asked for. Never on the
    /// code alone, and never on a reading FlexLib may have cached before the
    /// radio answered. The report is a status line off the transport, on the
    /// claim's own connection, after the claim opened (repair round four,
    /// <see cref="TransmitPowerReports"/>): a FlexLib property notification is
    /// raised by its setter's optimistic cache too, so it is not the radio's word.
    /// </summary>
    internal bool AlreadySetConfirmed(string command, uint code)
    {
        if (code != AlreadySetAnswer) return false;
        var change = PowerRoute.Classify(command);
        if (change == null || change.Value.Other != null || change.Value.RouteSlice != null) return false;
        lock (_gate)
        {
            bool rf = change.Value.Rf == null || _rfReported == change.Value.Rf;
            bool tune = change.Value.Tune == null || _tuneReported == change.Value.Tune;
            bool confirmed = rf && tune;
            Tracing.TraceLine("Check power " + Name + ": '" + command + "' answered 0x50000043; "
                + (confirmed ? "the radio's own report says that value, so it counts as accepted"
                    : "no report of that value from the radio, so it is not accepted"),
                confirmed ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);
            return confirmed;
        }
    }

    /// <summary>Which commands are power routes, and what they write (#1444, repair round three). Pure.</summary>
    internal static class PowerRoute
    {
        /// <summary>A power route's command: the transmit or tune power it writes, or why it changes power whatever it writes.</summary>
        /// <remarks>
        /// <c>RouteSlice</c>, <c>RouteAnt</c> and <c>RouteTransmit</c> (repair
        /// round five): a slice command that moves a transmit route, the antenna
        /// (<c>txant=</c>) or which slice transmits (<c>tx=</c>). It writes no
        /// power; it changes what a power setting means, which a claim holding
        /// a route must see.
        /// </remarks>
        /// <remarks>
        /// <c>RouteRemoved</c> (repair round six): <c>slice remove N</c>, which
        /// ends a route on that slice.
        /// </remarks>
        /// <remarks>
        /// <c>DriveIndex</c> and <c>Drive</c> (repair round nine): a transverter
        /// drive write carries its direction, the transverter and the dBm asked,
        /// so the hold can let a drive at or under the one in force go. It is
        /// still a power change whatever it writes for an OPEN claim (<c>Other</c>
        /// stays set), which it breaks.
        /// </remarks>
        internal readonly record struct Change(int? Rf, int? Tune, string? Other,
            int? RouteSlice = null, string? RouteAnt = null, bool? RouteTransmit = null, bool RouteRemoved = false,
            int? DriveIndex = null, double? Drive = null);

        /// <summary>The command FlexLib's <c>Slice.IsTransmitSlice</c> setter sends (repair round six): <c>slice set N tx=0|1</c>.</summary>
        internal static string TransmitSliceCommand(int index, bool transmit) =>
            "slice set " + index.ToString(CultureInfo.InvariantCulture) + " tx=" + (transmit ? "1" : "0");

        /// <summary>The command FlexLib's <c>Slice.Close</c> sends (repair round six): <c>slice remove N</c>.</summary>
        internal static string SliceRemoveCommand(int index) =>
            "slice remove " + index.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// The command FlexLib's <c>Slice.TXAnt</c> setter sends to put slice
        /// <paramref name="index"/>'s transmit on <paramref name="antenna"/>
        /// (repair round five): <c>slice set N txant=X</c>.
        /// </summary>
        internal static string TransmitAntennaCommand(int index, string antenna) =>
            "slice set " + index.ToString(CultureInfo.InvariantCulture) + " txant=" + antenna;

        /// <summary>A memory recall, <c>memory apply N</c> (repair round nine): a power change whatever it writes.</summary>
        internal static readonly Change MemoryRecall = new(null, null, "a memory recall");

        /// <summary>A tune of the transmit slice that leaves its band (repair round nine): a power change whatever it writes.</summary>
        internal static readonly Change TransmitSliceToAnotherBand = new(null, null, "a tune of the transmit slice to another band");

        /// <summary>
        /// <c>slice tune N F</c> read against <paramref name="radio"/> (#1444,
        /// repair round nine, blocking 4): <see cref="TransmitSliceToAnotherBand"/>
        /// when slice N is the transmit slice and F is outside the band it is on
        /// now, else null. A band change recalls that band's transmit power, and
        /// on an Aurora the maximum differs by band. The band is the app's own
        /// table (<see cref="HamBands.Bands.Query(ulong)"/>); a frequency in no
        /// band counts as another band unless both ends are the same frequency.
        /// "Now" is every band the slice may be on (repair round ten): the
        /// radio's own report of the slice (FlexLib's <see cref="Slice.Freq"/>)
        /// and every tune of ours to it written and not yet answered
        /// (<see cref="FlexBase.TransmitSliceTuneStaysInBand"/>).
        /// </summary>
        internal static Change? TransmitSliceTuneOn(Radio? radio, string command)
        {
            if (radio == null) return null;
            // The one reading of the grammar (repair round twelve): the evidence
            // records exactly the tunes this judges.
            if (!SliceTuneEvidence.ParseTune(command, out int index, out double mhz)) return null;
            Slice? slice;
            try { slice = radio.FindSliceByIndex(index); }
            catch { return TransmitSliceToAnotherBand; }   // unreadable: refused while held rather than guessed
            if (slice == null || !slice.IsTransmitSlice) return null;
            // Every band the slice may be on, a tune of ours still unanswered
            // included (repair round ten): the one decision RequestTune asks too.
            return FlexBase.TransmitSliceTuneStaysInBand(slice, mhz) ? null : TransmitSliceToAnotherBand;
        }

        /// <summary>Whether <paramref name="fromMhz"/> and <paramref name="toMhz"/> are in the same band of the app's table.</summary>
        internal static bool SameBand(double fromMhz, double toMhz)
        {
            static ulong Hz(double mhz) => mhz <= 0 ? 0 : (ulong)Math.Round(mhz * 1_000_000.0);
            ulong from = Hz(fromMhz), to = Hz(toMhz);
            if (from == to) return true;
            var a = HamBands.Bands.Query(from);
            var b = HamBands.Bands.Query(to);
            return a != null && b != null && a.Band == b.Band;
        }

        /// <summary>A transverter's drive: a power change whatever it writes (repair round four).</summary>
        internal static readonly Change TransverterDrive = new(null, null, "a transverter's drive");

        /// <summary>
        /// A transverter's drive of <paramref name="dbm"/> on transverter
        /// <paramref name="index"/>, with its direction (repair round nine): still
        /// <see cref="TransverterDrive"/>'s change whatever it writes for an open
        /// claim, and let through by the hold when it is at or under the drive in
        /// force on that transverter.
        /// </summary>
        internal static Change TransverterDriveTo(int index, double dbm) =>
            TransverterDrive with { DriveIndex = index, Drive = dbm };

        /// <summary>
        /// The command FlexLib's <c>Xvtr.MaxPower</c> setter sends for
        /// <paramref name="dbm"/> on transverter <paramref name="index"/>: its
        /// shape, <c>xvtr set N max_power=D.DD</c>. FlexLib clamps the number
        /// first (at most +15 dBm, at least -10), which changes the digits and
        /// never the route.
        /// </summary>
        internal static string TransverterDriveCommand(int index, double dbm) =>
            "xvtr set " + index.ToString(CultureInfo.InvariantCulture) + " max_power="
                + dbm.ToString("f2", CultureInfo.InvariantCulture);

        /// <summary>
        /// The command FlexLib's profile setter sends to load <paramref name="name"/>
        /// as a <paramref name="type"/> profile (repair round four), or null when
        /// it sends none (no name, or a type that is not a power route): the
        /// transmit setter strips every <c>*</c>; the global and microphone
        /// setters send the name as given. The microphone setter also sends
        /// nothing when the name is already its selection; the notice is still
        /// given then, which is conservative (a refusal, never a key).
        /// </summary>
        internal static string? ProfileLoadCommand(ProfileTypes type, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return type switch
            {
                ProfileTypes.global => "profile global load \"" + name + "\"",
                ProfileTypes.tx => "profile tx load \"" + name.Replace("*", "") + "\"",
                ProfileTypes.mic => "profile mic load \"" + name + "\"",
                _ => null,
            };
        }

        /// <summary>Null when <paramref name="command"/> changes no transmit or tune power.</summary>
        internal static Change? Classify(string command)
        {
            string c = command.Trim().ToLowerInvariant();
            if (c.StartsWith("slice set ", StringComparison.Ordinal)) return ClassifySlice(command.Trim());
            // A memory recall (repair round nine, Codex's twelfth recheck,
            // blocking 4): the radio applies the memory's frequency and mode to
            // its active slice, which can be the transmit slice, and a band
            // change recalls that band's transmit power (the 8600 bench,
            // 2026-11-09). A power change whatever it writes, as a profile load is.
            // Read by the evidence's own parser (repair round thirteen), so a
            // line one takes as a recall the other takes as one.
            if (SliceTuneEvidence.ParseRecall(command, out _)) return MemoryRecall;
            // A slice's removal ends any route on it (repair round six).
            if (c.StartsWith("slice remove ", StringComparison.Ordinal))
            {
                string[] parts = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return parts.Length >= 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int removed)
                    ? new Change(null, null, null, removed, null, null, RouteRemoved: true)
                    : null;
            }
            if (c.StartsWith("profile ", StringComparison.Ordinal))
            {
                foreach (var kind in new[] { "global", "tx", "transmit", "mic" })
                    if (c.StartsWith("profile " + kind + " load", StringComparison.Ordinal))
                        return new Change(null, null, "a " + kind + " profile load");
                return null;
            }
            if (c.StartsWith("transmit bandset ", StringComparison.Ordinal))
                return c.Contains("rfpower=", StringComparison.Ordinal) || c.Contains("tunepower=", StringComparison.Ordinal)
                    ? new Change(null, null, "a band's power") : null;
            if (c.StartsWith("xvtr set ", StringComparison.Ordinal))
            {
                if (!c.Contains("max_power=", StringComparison.Ordinal)) return null;
                // With its direction when the transverter and the dBm read
                // (repair round nine); otherwise whatever it writes, as before.
                string[] parts = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string? drive = Array.Find(parts, t => t.StartsWith("max_power=", StringComparison.Ordinal));
                return parts.Length >= 4 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int xi)
                       && drive != null && double.TryParse(drive.Substring("max_power=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out double dbm)
                    ? TransverterDriveTo(xi, dbm) : TransverterDrive;
            }
            if (!c.StartsWith("transmit set ", StringComparison.Ordinal)) return null;
            int? rf = null, tune = null;
            string? other = null;
            bool any = false;
            foreach (string token in c.Substring("transmit set ".Length).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = token.IndexOf('=');
                if (eq <= 0) continue;
                string key = token.Substring(0, eq), value = token.Substring(eq + 1);
                bool number = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
                switch (key)
                {
                    case "rfpower":
                        any = true;
                        if (number) rf = Math.Clamp(n, 0, 100); else other = "an unreadable transmit power";
                        break;
                    case "tunepower":
                        any = true;
                        if (number) tune = Math.Clamp(n, 0, 100); else other = "an unreadable tune power";
                        break;
                    case "max_power_level":
                        any = true;
                        other = "the power level ceiling";
                        break;
                }
            }
            return any ? new Change(rf, tune, other) : null;
        }

        /// <summary>
        /// A <c>slice set N ...</c> command (repair round five): a route change
        /// when it sets the transmit antenna or the transmit slice, else null.
        /// The antenna keeps its case, as the radio and FlexLib name it.
        /// </summary>
        private static Change? ClassifySlice(string command)
        {
            string[] tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 4 || !int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                return null;
            string? ant = null;
            bool? transmit = null;
            for (int i = 3; i < tokens.Length; i++)
            {
                int eq = tokens[i].IndexOf('=');
                if (eq <= 0) continue;
                string key = tokens[i].Substring(0, eq).ToLowerInvariant(), value = tokens[i].Substring(eq + 1);
                if (key == "txant") ant = value;
                else if (key == "tx") transmit = value != "0";
            }
            return ant == null && transmit == null ? null : new Change(null, null, null, index, ant, transmit);
        }
    }

    // The last transmit and tune power the RADIO reported on the claim's own
    // connection since the claim opened (repairs three and four), for an
    // "already set" answer to the check's own write. Set only from a status
    // line off the transport (OnRadioReport), never from FlexLib's cache.
    private int? _rfReported, _tuneReported;
    // The check wrote its own tune power, which is then what the claim holds.
    private bool _tuneOwn;

    /// <summary>
    /// A transmit status line from the radio, off the transport (repair round
    /// four): on the claim's own connection and after the claim opened, it is
    /// the radio's word, so it is what an "already set" answer is held to, and,
    /// once the radio has accepted the check's power, a different value breaks
    /// the claim. Whatever FlexLib's cache holds: a report of a value the cache
    /// already holds raises no property notification, so a claim that watched
    /// only the notification missed it (the off-air take's 1 W, confirmed by a
    /// raw command its cache never saw, then another client's 50 reported
    /// while the cache read 50 already).
    /// </summary>
    private void OnRadioReport(CommandConnection connection, TransmitPowerReports.Report report)
    {
        if (!ReferenceEquals(connection, Connection) || report.Sequence <= _reportMark) return;
        lock (_gate)
        {
            if (report.Tune is int tune)
            {
                _tuneReported = tune;
                // The radio's own word is the tune baseline (repair round
                // five), unless the check has written its own tune power.
                if (!_tuneOwn) { _tune = tune; PublishRulesLocked(); }
            }
            if (report.Rf is not int rf) return;
            _rfReported = rf;
            if (_state == 2 || _rf == null) return;
            // Armed, or reported after the check's own power command went out
            // (repair round five): either way the radio's word on this claim.
            bool counts = _armed || (_rfSentMark is long sent && report.Sequence > sent);
            if (counts && rf != _rf)
                BreakLocked("the radio reported transmit power " + rf.ToString(CultureInfo.InvariantCulture)
                    + ", not the " + _rf.Value.ToString(CultureInfo.InvariantCulture)
                    + (_armed ? " it accepted for the check" : " the check's command asked for, after that command went out"));
        }
    }

    /// <summary>
    /// FlexLib's cache moved (repairs three and four). Not the radio's word: the
    /// vendor setter raises this as it caches a value it was only asked to send,
    /// and so does the app's own cache update after a raw restore. So it never
    /// sets what the radio REPORTED; it can only break a claim the radio has
    /// accepted, which is the conservative direction (a refusal, never a key).
    /// </summary>
    private void OnReport(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "RFPower") return;
        lock (_gate)
        {
            if (_state == 2 || !_armed || _rf == null) return;
            int now = Radio.RFPower;
            if (now != _rf)
                BreakLocked("FlexLib's reading moved to transmit power " + now.ToString(CultureInfo.InvariantCulture)
                    + ", not the " + _rf.Value.ToString(CultureInfo.InvariantCulture) + " the radio accepted for the check");
        }
    }

    // ── The transmit route, held in the claim (repair round five) ─────────

    // The slice and the XVT antenna the check's route write asked for; null
    // when the claim holds no route (a claim on the amplifier's scale, or a
    // route the radio's own word never established).
    private Slice? _routeSlice;
    private string? _routeAnt;
    // The route report sequence at the route write's send, and at the radio's
    // acceptance of it: a report counts only after the acceptance, so a line
    // the radio sent before it took the write is never read as its answer.
    private long _routeAskedMark;
    private long? _routeAcceptedMark;
    // Confirmed by the radio's own report after its acceptance; written once.
    private volatile bool _routeHeld;
    private readonly System.Threading.Tasks.TaskCompletionSource<bool> _routeSettled =
        new(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The check's own route write, <c>slice set N txant=XVT..</c>, is about to
    /// be sent (repair round five). Called on the sending thread immediately
    /// before the bytes, so the route is the claim's before its own notice is
    /// given, and the report sequence is marked at the send.
    /// </summary>
    internal void RouteAsked(Slice slice, string antenna)
    {
        lock (_gate)
        {
            if (_state == 2) return;
            _routeSlice = slice;
            _routeAnt = antenna;
            _routeAskedMark = TransmitRouteReports.Sequence;
            _routeAcceptedMark = null;
            PublishRulesLocked();
        }
    }

    /// <summary>The radio's reply to the route write: success marks where its reports start counting; anything else breaks the claim.</summary>
    internal void RouteAnswered(uint code)
    {
        lock (_gate)
        {
            if (_state == 2 || _routeAnt == null) return;
            if (code == 0) { _routeAcceptedMark = TransmitRouteReports.Sequence; return; }
            BreakLocked("the radio refused the check's transmit route " + _routeAnt + " (0x"
                + code.ToString("X8", CultureInfo.InvariantCulture) + ")");
        }
    }

    /// <summary>
    /// The route was accepted but the radio never reported it (repair round
    /// five): the claim holds no route, so its promise must be converted on
    /// the amplifier's scale. Traced with <paramref name="why"/>.
    /// </summary>
    internal void RouteUnproven(string why)
    {
        lock (_gate)
        {
            if (_routeHeld) return;
            _routeSlice = null;
            _routeAnt = null;
            PublishRulesLocked();
            Tracing.TraceLine("Check power " + Name + ": no transmit route is held (" + why
                + "), so its promise is on the amplifier's scale", System.Diagnostics.TraceLevel.Warning);
        }
    }

    /// <summary>True once the radio has reported, after accepting it, the very route the check asked for.</summary>
    internal bool RouteHeld => _routeHeld;

    /// <summary>Completes true when the route is confirmed, false when the claim breaks.</summary>
    internal System.Threading.Tasks.Task<bool> RouteSettled => _routeSettled.Task;

    /// <summary>
    /// A slice status line from the radio, off the transport (repair round
    /// five): on the claim's own connection, for the route's slice, after the
    /// radio accepted the route write, the antenna it reports confirms the
    /// route or breaks the claim; the slice's removal, its losing the transmit,
    /// or another slice taking it breaks the claim too.
    /// </summary>
    private void OnRouteReport(CommandConnection connection, TransmitRouteReports.Report report)
    {
        if (!ReferenceEquals(connection, Connection)) return;
        lock (_gate)
        {
            if (_state == 2 || _routeAnt == null || _routeSlice == null) return;
            if (RouteReportBreaksLocked(report, afterAcceptanceOnly: true) is { } broke) { BreakLocked(broke); return; }
            if (report.Sequence <= _routeAskedMark) return;
            if (_routeAcceptedMark is not long accepted || report.Sequence <= accepted) return;
            if (report.Slice != _routeSlice.Index || report.TxAnt == null || report.Removed || report.Transmit == false) return;
            if (_routeHeld) return;
            _routeHeld = true;
            Tracing.TraceLine("Check power " + Name + ": the radio reported transmit antenna " + _routeAnt + " on slice "
                + _routeSlice.Index.ToString(CultureInfo.InvariantCulture) + " after accepting it; the route is held",
                System.Diagnostics.TraceLevel.Info);
            _routeSettled.TrySetResult(true);
        }
    }

    /// <summary>
    /// Why the radio's slice report moves the route this claim holds, or null
    /// (factored out of <see cref="OnRouteReport"/> in repair round eight, so the
    /// claim's break and the backstop watch read a report the same way). Only a
    /// report after the route's own acceptance counts. Caller holds <c>_gate</c>.
    /// </summary>
    private string? RouteReportBreaksLocked(TransmitRouteReports.Report report, bool afterAcceptanceOnly)
    {
        if (_routeAnt == null || _routeSlice == null) return null;
        if (afterAcceptanceOnly)
        {
            if (report.Sequence <= _routeAskedMark) return null;
            if (_routeAcceptedMark is not long accepted || report.Sequence <= accepted) return null;
        }
        bool sameSlice = report.Slice == _routeSlice.Index;
        string where = " (the check holds " + _routeAnt + " on slice " + _routeSlice.Index.ToString(CultureInfo.InvariantCulture) + ")";
        if (sameSlice && report.Removed) return "the radio removed the slice the check's transmit route is on" + where;
        if (sameSlice && report.Transmit == false) return "the radio reported the route's slice is no longer the transmit slice" + where;
        if (!sameSlice && report.Transmit == true)
        {
            // Only a slice of THIS client's moves our transmitter (repair
            // round six): in MultiFlex each GUI client designates its own
            // transmit slice and every client sees every slice's status.
            // Another client's only on positive evidence (repair round
            // seven, TransmitRouteReports.IsAnotherClients): a non-zero
            // owner the radio reported in this slice's lifetime, on this
            // connection, that is not our known handle. Zero, never
            // reported, or our handle unknown is treated as ours.
            uint ours = _rig.OwnClientHandle;
            if (TransmitRouteReports.IsAnotherClients(report.Owner, ours))
            {
                Tracing.TraceLine("Check power " + Name + ": slice " + report.Slice.ToString(CultureInfo.InvariantCulture)
                    + " of client 0x" + report.Owner!.Value.ToString("X8", CultureInfo.InvariantCulture)
                    + " is that client's transmit slice; not ours, so the claim stands", System.Diagnostics.TraceLevel.Verbose);
                return null;
            }
            return "the radio reported slice " + report.Slice.ToString(CultureInfo.InvariantCulture) + " as the transmit slice"
                + OwnershipUnproven(report.Owner, ours) + where;
        }
        if (!sameSlice || report.TxAnt == null) return null;
        if (!string.Equals(report.TxAnt, _routeAnt, StringComparison.Ordinal))
            return "the radio reported transmit antenna " + report.TxAnt + where;
        return null;
    }

    /// <summary>
    /// The held route, asked with nothing but memory (repair round five): null
    /// while FlexLib's own record of the route's slice still says the route
    /// (its antenna, and that it transmits); otherwise why not. FlexLib's
    /// setters cache before they send, so a route moved by this client through
    /// any path is in that record before its bytes; the radio's own reports
    /// break the claim above.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Not the slice object alone (repair round six).</b> Codex's ninth
    /// recheck: FlexLib's <c>IsTransmitSlice</c> setter caches only the slice
    /// it is set on, and <c>Slice.Close</c> takes the slice out of the roster
    /// without clearing its flag, so the claim's own slice object still said
    /// "XVT-A, transmitting" after the designation had moved or the slice had
    /// gone, until the radio reported. So the route is also asked of what
    /// cannot be stale in that way (<see cref="DesignationRefusalNow"/>): the
    /// slice must still be in the radio's live roster, no OTHER slice of this
    /// client may be designated transmit (FlexLib's setter writes that flag
    /// before it sends, which is how a designation in flight through FlexLib
    /// reads), and no designation this client has asked for may still be on
    /// its way (<see cref="FlexBase.TransmitDesignationInFlight"/>, the app's
    /// queued moves, which FlexLib has not seen yet).
    /// </para>
    /// </remarks>
    private string? RouteRefusalNow()
    {
        if (!_routeHeld) return null;
        var slice = Volatile.Read(ref _routeSlice);
        string? antenna = Volatile.Read(ref _routeAnt);
        if (slice == null || antenna == null) return "the check's transmit route is no longer recorded";
        // One settled status of the route's slice (repair round seventeen): its
        // antenna and its designation read from the same status, never half of
        // one, and never from a slice FlexLib has ended. Both must be the
        // radio's reported word in this object's life (repair round eighteen):
        // a default or an optimistic cache never asserts the route.
        if (!SettledRead(slice, SliceReported.Designation | SliceReported.TransmitAntenna, s => (s.TXAnt, s.IsTransmitSlice), out var routeNow))
            return "slice " + slice.Index.ToString(CultureInfo.InvariantCulture)
                + ", which holds the check's route, " + (slice.LifeEnded ? "has been removed"
                    : "has no settled status to read, or the radio has not reported its designation and transmit antenna");
        var (txAnt, transmits) = routeNow;
        if (!string.Equals(txAnt, antenna, StringComparison.Ordinal))
            return "slice " + slice.Index.ToString(CultureInfo.InvariantCulture) + " now transmits on " + txAnt
                + ", not the check's " + antenna;
        if (!transmits)
            return "slice " + slice.Index.ToString(CultureInfo.InvariantCulture) + ", which holds the check's route, no longer transmits";
        return DesignationRefusalNow(slice);
    }

    /// <summary>
    /// The transmit designation and the route slice's lifetime, read from the
    /// radio's live roster and this client's own requests (repair round six):
    /// null while <paramref name="slice"/> is still in the roster, is this
    /// client's only designated transmit slice, and no designation move of
    /// this client's is on its way; otherwise why not. Memory only, and the
    /// roster's lock is only TRIED (a key at its bytes never waits on it): a
    /// roster that cannot be read refuses.
    /// </summary>
    private string? DesignationRefusalNow(Slice slice)
    {
        string where = "slice " + slice.Index.ToString(CultureInfo.InvariantCulture);
        if (_rig.TransmitDesignationInFlight(slice) is { } inFlight)
            return inFlight + ", so " + where + " may no longer carry the check's route";
        // FlexLib's own list, read without its getter (repair round seven): the
        // getter takes the list's lock with no bound, so a thread holding it
        // (FlexLib's RemoveAllSlices holds it across its removal callbacks)
        // would stall this question, and the key's write gate with it.
        var roster = FlexBase.SliceRosterOf(Radio);
        if (roster == null) return "the radio's slice roster is gone, or could not be reached";
        Slice[] slices;
        if (!Monitor.TryEnter(roster, 100)) return "the radio's slice roster could not be read at the key";
        try { slices = roster.ToArray(); }
        finally { Monitor.Exit(roster); }
        if (Array.IndexOf(slices, slice) < 0)
            return where + ", which holds the check's route, is no longer in the radio's slice roster";
        uint ours = _rig.OwnClientHandle;
        var connection = Connection as CommandConnection;
        foreach (var other in slices)
        {
            if (other == null || ReferenceEquals(other, slice)) continue;
            // Another slice's designation only from a settled status (repair
            // round seventeen): FlexLib lists a new slice before its first status
            // is applied, as a receive slice by default, so a slice of ours the
            // radio is creating as the transmit slice read as receive until its
            // status finished. Unknown is refused, as unproven is below.
            if (other.LifeEnded) continue;   // ended by FlexLib: no longer a slice of the radio's
            // Its designation the radio's reported word (repair round eighteen):
            // FlexLib's default is receive, and the radio's first line for a
            // slice often carries no tx key at all.
            if (!SettledRead(other, SliceReported.Designation, s => (s.IsTransmitSlice, s.ClientHandle, s.Reported), out var otherNow))
                return "slice " + other.Index.ToString(CultureInfo.InvariantCulture)
                    + "'s designation is not yet known (its status has not settled, or the radio has not reported it), so the transmitter may no longer be on " + where;
            var (otherTransmits, otherHandle, otherReported) = otherNow;
            if (!otherTransmits) continue;
            // Another client's only if this object's owner is the radio's
            // reported word too (repair round eighteen): the cached handle
            // defaults to zero, and a status applied outside the parser never
            // makes it known.
            if ((otherReported & SliceReported.Owner) == 0) otherHandle = 0;
            // Another client's own transmit slice is ordinary MultiFlex (each
            // GUI client designates one); only ours moves our transmitter.
            // Another client's only on positive evidence (repair round seven):
            // the one rule the report path asks, on the radio's own reported
            // owner for this index on the claim's connection, AND FlexLib's
            // cached handle on this very slice object agreeing with it. The
            // cache alone is not evidence (it defaults to zero, and a slice
            // index reused after a removal starts a new object at zero); the
            // agreement ties the report to this object's lifetime, since one
            // status line sets both.
            uint? reported = TransmitRouteReports.OwnerOf(connection, other.Index);
            if (TransmitRouteReports.IsAnotherClients(reported, ours) && otherHandle == reported) continue;
            return "slice " + other.Index.ToString(CultureInfo.InvariantCulture) + " is designated transmit too and is not proven another client's"
                + OwnershipUnproven(reported, ours)
                + (reported is uint r && r != otherHandle ? " (the slice's own cached owner is 0x"
                    + otherHandle.ToString("X8", CultureInfo.InvariantCulture) + ")" : "")
                + ", so the transmitter may no longer be on " + where;
        }
        return null;
    }

    /// <summary>Why a designation's owner is not positive evidence of another client, for the trace (repair round seven).</summary>
    private static string OwnershipUnproven(uint? reported, uint ours) =>
        reported == null ? " (whose slice it is was never reported in its lifetime)"
        : ours == FlexBase.NoClientHandle || ours == 0 ? " (this client's handle is not known)"
        : reported == ours ? " (it is this client's)"
        : "";

    private void BreakLocked(string why)
    {
        if (_broken != null) return;
        _broken = why;
        // A broken claim holds no route (repair round seven): a take never
        // labels its power from a claim that stopped holding.
        _routeHeld = false;
        _routeSettled.TrySetResult(false);
        Tracing.TraceLine("Check power " + Name + ": the power the radio accepted no longer stands, so nothing keys on it: " + why,
            System.Diagnostics.TraceLevel.Warning);
    }

    /// <summary>Why the claim no longer holds by its own record, or null.</summary>
    internal string? Broken { get { lock (_gate) return _broken ?? (_state == 2 ? "the check's power claim was released" : null) ?? RouteRefusalNow(); } }

    /// <summary>
    /// <see cref="Broken"/> with no lock (#1444, repair round three), for the
    /// key's question at the bytes, which must only read memory: every break
    /// is recorded in <see cref="_broken"/> once, a reference written whole.
    /// </summary>
    // A check's key at its bytes (repair round four): 0 not yet, 1 committed at
    // the bytes, 2 revoked by a check that stopped waiting for it.
    private int _keyBytes;

    /// <summary>
    /// The key's question at the bytes, under the transport's write gate (repair
    /// rounds three and four): null when the claim still holds, and then the
    /// key is COMMITTED to its bytes in the same step; otherwise why not. A key
    /// revoked before this is refused here, whatever else holds.
    /// </summary>
    internal string? CommitKeyAtTheBytes()
    {
        if (BrokenNow is { } broken) return broken;
        return Interlocked.CompareExchange(ref _keyBytes, 1, 0) == 2
            ? "the check stopped waiting for its key, so it is never written now"
            : null;
    }

    /// <summary>
    /// A check that stops waiting for its key revokes it (repair round four):
    /// true when the key had not reached its bytes, and now never will (the
    /// claim is broken too); false when it was already committed at its bytes,
    /// so its write is under way.
    /// </summary>
    internal bool RevokeKey(string why)
    {
        int was = Interlocked.CompareExchange(ref _keyBytes, 2, 0);
        if (was == 1) return false;
        lock (_gate) BreakLocked(why);
        return true;
    }

    internal string? BrokenNow =>
        Volatile.Read(ref _broken) ?? (Volatile.Read(ref _state) == 2 ? "the check's power claim was released" : null)
            ?? RouteRefusalNow();

    /// <summary>
    /// The check's promise, held against the power the radio accepted (#1444,
    /// repair round three): zero, the floor, at or under the cap, or 1 W. A
    /// power outside it breaks the claim here, so the key's last look at the
    /// window and its question at the bytes both refuse. Asked once the writes
    /// are accepted; the check makes no power write of its own after it, and
    /// anything that changes the power later breaks the claim on its own.
    /// </summary>
    /// <remarks>
    /// Held in the radio's own 0 to 100 settings (#1444, repair round four):
    /// <paramref name="settings"/> are the settings that keep the promise on
    /// this radio's scale (<see cref="AudioCheckPowerRule.Settings"/>), so an
    /// Aurora's accepted 10, about 50 W, does not keep a 10 W cap.
    /// <paramref name="promise"/> says it in words for the trace.
    /// </remarks>
    internal void Promise(AudioCheckPowerSettings settings, string promise)
    {
        lock (_gate)
        {
            // What a write may still go up to while the check holds the
            // transmitter, and what the backstop reads a report against
            // (repair round eight).
            _promiseSettings = settings;
            PublishRulesLocked();
            if (_rfUnseen || _rf == null)
            {
                BreakLocked("no transmit power of the check's own was seen to hold against its promise of " + promise);
                return;
            }
            if (!settings.Keeps(_rf.Value))
                BreakLocked("the radio accepted transmit power setting " + _rf.Value.ToString(CultureInfo.InvariantCulture)
                    + ", which is not the check's promise of " + promise + " (" + settings + ")");
        }
    }

    /// <summary>Break the claim for good, for <paramref name="why"/> (repair round five).</summary>
    internal void Refuse(string why) { lock (_gate) BreakLocked(why); }

    /// <summary>The check's queued key takes the claim: from now only it closes it.</summary>
    internal bool TryTake() => Interlocked.CompareExchange(ref _state, 1, 0) == 0;

    /// <summary>Close it, unless a queued key has taken it (that key closes it when it runs).</summary>
    internal void ReleaseUnlessTaken()
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0) { _routeHeld = false; Unsubscribe(); }
    }

    /// <summary>
    /// Close it whoever holds it. Idempotent. Closed by its own key's run with
    /// that key WRITTEN (<paramref name="keyWritten"/>), the route it held stays
    /// held: that key went out on it, and a take of that carrier is labelled by
    /// it. Closed any other way, it holds no route (repair rounds seven and eight).
    /// </summary>
    internal void Close(bool keyWritten = false)
    {
        int was = Interlocked.Exchange(ref _state, 2);
        // Whenever no key of its was written (repair round eight, Codex's
        // eleventh recheck): a key that took the claim and was then withheld
        // at its bytes, or never ran, went out on no route, so nothing labels
        // a take by it. Only its own key's write keeps the route held.
        if (!keyWritten) _routeHeld = false;
        if (was != 2) Unsubscribe();
    }

    private void Unsubscribe()
    {
        lock (s_live)
        {
            s_live.Remove(this);
            FlexBase.PublishCommandLineClaims(s_live.ToArray());
        }
        _rig.AppInitiatedRadioSettingWritten -= _onAppWrite;
        _rig.OperatorChangedRadioSetting -= _onOperatorWrite;
        Radio.PropertyChanged -= _onReport;
        TransmitPowerReports.Reported -= _onRadioReport;
        TransmitRouteReports.Reported -= _onRouteReport;
        // The open claim's hold on its rosters ends here; a check key of its
        // that may still hold keeps them following the radio (repair round
        // fifteen), and the last holder to go retires them.
        ReleaseRoster();
    }

    /// <summary>
    /// A holder that reads this claim's rosters (repair round fifteen): the
    /// open claim, from its opening, and each check key bound to it while that
    /// key may hold (<see cref="FlexBase.NoteKeyPowerClaim"/>). The first holder
    /// subscribes the rosters to FlexLib's slice and transverter changes and
    /// takes fresh copies; <see cref="ReleaseRoster"/> by the last retires them.
    /// No lock of FlexLib's is taken under <see cref="_rosterLife"/>.
    /// </summary>
    internal void AcquireRoster()
    {
        bool first;
        lock (_rosterLife)
        {
            first = _rosterHolders++ == 0;
            if (first)
            {
                Radio.SliceAdded += _onSliceAdded;
                Radio.SliceRemoved += _onSliceRemoved;
                Radio.XvtrAdded += _onXvtrAdded;
                Radio.XvtrRemoved += _onXvtrRemoved;
                Radio.PropertyChanged += _onSliceList;
            }
        }
        if (!first) return;
        RefreshSliceRoster();
        RefreshXvtrRoster();
    }

    /// <summary>One holder of the rosters has settled (<see cref="AcquireRoster"/>); the last retires them.</summary>
    internal void ReleaseRoster()
    {
        lock (_rosterLife)
        {
            if (_rosterHolders == 0 || --_rosterHolders != 0) return;
            Radio.SliceAdded -= _onSliceAdded;
            Radio.SliceRemoved -= _onSliceRemoved;
            Radio.XvtrAdded -= _onXvtrAdded;
            Radio.XvtrRemoved -= _onXvtrRemoved;
            Radio.PropertyChanged -= _onSliceList;
        }
    }

    /// <summary>For tests: how many holders read this claim's rosters now (0: retired).</summary>
    internal int RosterHoldersForTests { get { lock (_rosterLife) return _rosterHolders; } }
}

public partial class FlexBase
{
    // ── The transmit designation and a slice's removal, noticed (#1444, repair round six) ──

    private static readonly System.Reflection.FieldInfo? s_slicesField =
        typeof(Radio).GetField("_slices", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>
    /// FlexLib's own slice list for <paramref name="radio"/>, the object its
    /// <c>SliceList</c> getter locks and returns, read WITHOUT that getter
    /// (#1444, repair round seven), so a caller can take its lock with a bound
    /// (<see cref="Monitor.TryEnter(object, int)"/>). Null when the field is not
    /// found (a FlexLib upgrade that renamed it; a test pins it) or not set:
    /// every caller then refuses, as for a roster that could not be read.
    /// </summary>
    internal static System.Collections.Generic.List<Slice>? SliceRosterOf(Radio radio)
    {
        try { return s_slicesField?.GetValue(radio) as System.Collections.Generic.List<Slice>; }
        catch { return null; }
    }

    /// <summary>The handle value that means "this client's handle is not known yet".</summary>
    internal const uint NoClientHandle = noClient;

    /// <summary>
    /// This client's own GUI client handle, by the radio's word
    /// (<c>consumeClientReport</c>), or <see cref="NoClientHandle"/>: the ONE
    /// notion of "ours" (repair round six), read by the check's key
    /// confirmation (<see cref="OwnKeyConfirmedAsync"/>) and by its power
    /// claim's reading of slice designations.
    /// </summary>
    internal uint OwnClientHandle => clientHandle;

    /// <summary>A designation this client has asked for and not yet handed to FlexLib (queued).</summary>
    internal sealed class PendingDesignation
    {
        internal PendingDesignation(Slice target, bool transmit) { Target = target; Transmit = transmit; }
        internal Slice Target { get; }
        internal bool Transmit { get; }
    }

    private PendingDesignation? _txDesignationPending;

    /// <summary>
    /// The latest transmit designation this client has queued and not yet sent
    /// (repair round six), or null. The app's <see cref="TXVFO"/> setter and
    /// <see cref="ClearTransmitSlice"/> queue theirs: until the queue runs,
    /// FlexLib has seen nothing, and its old transmit slice still reads as
    /// designated. A pending move whose slice is no longer in the roster (a
    /// queue cleared by a reconnect) is not read as one.
    /// </summary>
    internal PendingDesignation? PendingTransmitDesignation => Volatile.Read(ref _txDesignationPending);

    /// <summary>
    /// Why a claim holding its route on <paramref name="routeSlice"/> must not
    /// key while a designation of this client's is queued, or null: any
    /// pending designation other than "<paramref name="routeSlice"/> transmits".
    /// The roster check is the claim's (it holds the roster snapshot).
    /// </summary>
    internal string? TransmitDesignationInFlight(Slice routeSlice)
    {
        var pending = PendingTransmitDesignation;
        if (pending == null || (pending.Transmit && ReferenceEquals(pending.Target, routeSlice))) return null;
        var roster = theRadio is { } radio ? SliceRosterOf(radio) : null;   // bounded (repair round seven)
        bool live;
        if (roster == null || !System.Threading.Monitor.TryEnter(roster, 100)) live = true;   // unreadable: count it
        else try { live = roster.Contains(pending.Target); } finally { System.Threading.Monitor.Exit(roster); }
        if (!live) return null;
        return "a transmit designation of this client's is on its way (slice "
            + pending.Target.Index.ToString(CultureInfo.InvariantCulture) + (pending.Transmit ? " to transmit" : " to stop transmitting") + ")";
    }

    /// <summary>
    /// Queue a designation of <paramref name="s"/> (repair round six): recorded
    /// as pending at once, and sent through <see cref="DesignateTransmitSlice"/>
    /// when the queue runs; the pending record is cleared then, unless a newer
    /// one has replaced it.
    /// </summary>
    private void QueueTransmitDesignation(Slice s, bool transmit, string route) => QueueTransmitDesignationUnless(s, transmit, route, null);

    /// <param name="refusedAtItsRun">Asked as the queue runs it; true sends nothing.</param>
    private void QueueTransmitDesignationUnless(Slice s, bool transmit, string route, Func<bool>? refusedAtItsRun)
    {
        var mine = new PendingDesignation(s, transmit);
        Volatile.Write(ref _txDesignationPending, mine);
        // Cleared however the item ends (repair round seven): when it runs, when
        // the queue drops it unrun, and when the queue refuses it outright. A
        // record left behind would refuse every check until a later designation.
        void Clear() => Interlocked.CompareExchange(ref _txDesignationPending, null, mine);
        bool queued = q.Enqueue((FunctionDel)(() =>
        {
            try { if (refusedAtItsRun?.Invoke() != true && StillOurs(s)) DesignateTransmitSlice(s, transmit, route); }
            finally { Clear(); }
        }), transmit ? "IsTransmitSlice" : "ClearTransmitSlice", Clear);
        if (!queued) Clear();
    }

    /// <summary>
    /// THE one place this client sets a slice's transmit designation (repair
    /// round six): the typed notice first, in FlexLib's own shape, then
    /// FlexLib's setter, which caches the flag on <paramref name="s"/> only
    /// and sends <c>slice set N tx=</c>. A designation moved away from a
    /// check's route slice breaks its claim as it is sent.
    /// <c>Radios.Tests.CheckPowerNoticeShapeTests</c> holds every assignment
    /// of <c>IsTransmitSlice</c> in the app to this method.
    /// </summary>
    internal void DesignateTransmitSlice(Slice s, bool transmit, string route)
    {
        // Refused while an Audio Check holds the transmitter on another route
        // (repair round eight): nothing is sent.
        if (CheckPowerClaim.TransmitSliceGoingOut(s.Radio ?? theRadio, s.Index, transmit, route) != null) return;
        s.IsTransmitSlice = transmit;
    }

    /// <summary>
    /// THE one place this client closes a slice (repair round six): the typed
    /// removal notice first, in FlexLib's own shape, then <c>Slice.Close</c>,
    /// which sends <c>slice remove N</c> and takes the slice out of the roster
    /// without clearing its transmit flag. A check whose route is on that
    /// slice is broken as the removal is sent; the claim's roster read catches
    /// a close that comes any other way.
    /// </summary>
    /// <returns>False when the removal was refused and nothing was sent (repair round eight).</returns>
    internal static bool CloseSliceNoticed(Slice slice, string route)
    {
        // Refused while an Audio Check's route is on this slice (repair round
        // eight): the slice stays.
        if (CheckPowerClaim.SliceRemovalGoingOut(slice.Radio, slice.Index, route) != null) return false;
        slice.Close();
        return true;
    }

    [ThreadStatic] private static CheckPowerClaim? t_keyPowerClaim;

    /// <summary>
    /// Why a check's accepted power no longer governs a key from this rig, or null
    /// when it still does (#1444, repair round two): no claim at all, a claim
    /// broken by another power, or a radio or command connection that is not the
    /// one the power was accepted on. Asked at the check's admission; the queued
    /// key asks the same at its write.
    /// </summary>
    public string? CheckPowerClaimRefusal(CheckPowerClaim? claim) =>
        claim == null ? "no power the radio accepted is held for the check" : ClaimRefusalOn(claim, theRadio, theRadio?.CurrentCommandConnection);

    private static string? ClaimRefusalOn(CheckPowerClaim claim, Radio? radio, object? connection)
    {
        if (claim.Broken is { } broken) return broken;
        if (radio == null || !ReferenceEquals(radio, claim.Radio)) return "the radio is not the one that accepted the check's power";
        if (!radio.Connected) return "the radio's connection fell after it accepted the check's power";
        if (!ReferenceEquals(connection, claim.Connection) || !ReferenceEquals(radio.CurrentCommandConnection, claim.Connection))
            return "the radio's command connection changed after it accepted the check's power";
        return null;
    }

    /// <summary>
    /// Around the check's own key (<c>KeyForCheck</c>): the key that call queues
    /// is bound to <paramref name="claim"/> and is not written unless the claim
    /// still holds at its write. Thread-static, so only the key asked inside this
    /// scope, on this thread, is bound.
    /// </summary>
    public IDisposable KeyBoundToPowerClaim(CheckPowerClaim? claim) => new KeyClaimScope(claim);

    private sealed class KeyClaimScope : IDisposable
    {
        private readonly CheckPowerClaim? _outer;
        public KeyClaimScope(CheckPowerClaim? claim) => _outer = SwapKeyPowerClaim(claim);
        public void Dispose() => SwapKeyPowerClaim(_outer);
    }

    private static CheckPowerClaim? SwapKeyPowerClaim(CheckPowerClaim? claim)
    {
        var outer = t_keyPowerClaim;
        t_keyPowerClaim = claim;
        return outer;
    }

    /// <summary>The claim a key asked now on this thread would take, without taking it (repair round nine): the check's own key is the one key the hold does not refuse.</summary>
    private static CheckPowerClaim? PeekKeyPowerClaim() => t_keyPowerClaim;

    /// <summary>The claim the key being queued on this thread must hold, taken by that key; null when none.</summary>
    private static CheckPowerClaim? TakeKeyPowerClaim()
    {
        var claim = t_keyPowerClaim;
        if (claim == null) return null;
        t_keyPowerClaim = null;
        // A claim already released cannot be taken; the key still carries it,
        // so its write is refused on that ground.
        claim.TryTake();
        return claim;
    }

    /// <summary>Release a check's claim it no longer needs. Does nothing once a queued key has taken it.</summary>
    public void ReleaseCheckPowerClaim(CheckPowerClaim? claim) => claim?.ReleaseUnlessTaken();

    /// <summary>
    /// Load a global, transmit or microphone profile through FlexLib's setter,
    /// with its power notice given first in the very shape the setter sends
    /// (#1444, repairs three and four): it breaks every check's power claim on
    /// <paramref name="radio"/>, whatever the profile holds. The one place the
    /// notice and the setter meet, so neither can be called without the other.
    /// The transmit load is our own power write, as it always was.
    /// </summary>
    /// <returns>False when nothing was loaded because an Audio Check holds the
    /// transmitter (repair round eight); the refusal is traced.</returns>
    private bool LoadProfileOnRadio(Radio radio, ProfileTypes type, string name)
    {
        string kind = type == ProfileTypes.tx ? "tx" : type.ToString();
        if (CheckPowerClaim.CommandGoingOut(radio, CheckPowerClaim.PowerRoute.ProfileLoadCommand(type, name),
                "the " + kind + " profile setter") != null)
            return false;
        switch (type)
        {
            case ProfileTypes.global: radio.ProfileGlobalSelection = name; break;
            case ProfileTypes.tx: using (OurPowerWrite()) radio.ProfileTXSelection = name; break;
            case ProfileTypes.mic: radio.ProfileMICSelection = name; break;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, "not a profile a check's power notice covers");
        }
        return true;
    }

    /// <summary>
    /// Send <paramref name="command"/> through FlexLib's public reply-bearing
    /// path with its power notice given first, from the one string (#1444,
    /// repair round four): a raw route's notice cannot differ from what it
    /// sends. Returns FlexLib's sequence number (0 when not sent).
    /// </summary>
    internal static int SendReplyCommandNoticed(Radio radio, ReplyHandler handler, string command,
        string route, bool whateverItWrites = false)
    {
        // A raw tune start is not sent while a check holds the transmitter
        // (#1444, repair round seven): the one gate at the rig, for a path that
        // reaches no setter.
        if (IsRawTuneStart(command) && CheckHoldingTransmitterWhyOn(radio, null) is { } held)
        {
            Tracing.TraceLine("Not sent while an Audio Check holds the transmitter (" + held + "): " + route + ": " + command.Trim(),
                System.Diagnostics.TraceLevel.Warning);
            return 0;
        }
        // A power or route command an Audio Check's hold refuses is not sent
        // (repair round eight): 0, as for any send that did not go.
        if (CheckPowerClaim.CommandGoingOut(radio, command, route, whateverItWrites) != null) return 0;
        return SendReplyCommandRecorded(radio, handler, command, route);
    }

    /// <summary>
    /// Send <paramref name="command"/> through FlexLib's public reply-bearing
    /// path with the safety evidence it writes recorded (#1444, repair round
    /// eleven): a transverter drive (<see cref="TransverterDriveEvidence"/>) or
    /// a slice tune (<see cref="SliceTuneEvidence"/>), from before its bytes
    /// until the radio resolves it, its reply resolving it ahead of
    /// <paramref name="handler"/>. No hold is asked here: the noticed send asks
    /// first, and a send that is never a power route (a Listenback listener's
    /// own tune) comes here directly. Returns FlexLib's sequence number (0 when
    /// not sent).
    /// </summary>
    internal static int SendReplyCommandRecorded(Radio radio, ReplyHandler handler, string command, string road) =>
        SendReplyCommandRecorded(radio, handler, command, road, out _);

    /// <summary>
    /// <see cref="SendReplyCommandRecorded(Radio, ReplyHandler, string, string)"/>,
    /// saying whether the command was really written (#1444, repair round
    /// twelve, Codex's fifteenth recheck, blocking 2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The record follows the write's own outcome.</b> The command's
    /// evidence is recorded before its bytes, then kept only when the write pin
    /// says its writer returned without an exception (<c>CommandWritePin.Written</c>,
    /// MIGRATION.md item 22), dated at that moment through the pin's
    /// <c>OnWritten</c>. A write the pin refused before its writer was called
    /// (another connection, an ended one, the write's own question, its
    /// question at the bytes) is withdrawn: it never reached the radio. A write
    /// whose writer was called and then failed or threw is UNCERTAIN (repair
    /// round thirteen, Codex's sixteenth recheck): its bytes may have reached
    /// the stream, so its evidence is kept pending, dated at the failure, until
    /// its own reply resolves it or the connection changes, and
    /// <paramref name="written"/> stays false (not proven).
    /// FlexLib's positive sequence number is NOT
    /// evidence that a write happened (<c>Radio.SendCommand</c> returns it
    /// whatever the pin decided), so it is returned to the caller unchanged and
    /// never read here.
    /// </para>
    /// <para>
    /// <b>The pin.</b> Inside a pinned step (<c>StepOnPinnedTarget</c>) its pin
    /// is used (a new pin would take its questions away); otherwise a pin of its own on the connection
    /// captured here, as <c>Radio.SendCommandForced</c> makes one, so the
    /// evidence is recorded on the connection the bytes really go to: a
    /// reconnect between the capture and the write refuses the write rather
    /// than sending it on a connection whose book never saw it.
    /// </para>
    /// <para>
    /// A command that is none of a drive, a tune or a memory recall is sent as
    /// it always was, unpinned.
    /// </para>
    /// </remarks>
    internal static int SendReplyCommandRecorded(Radio radio, ReplyHandler handler, string command, string road, out bool written) =>
        SendReplyCommandRecorded(radio, handler, command, road, out written, null);

    /// <summary>
    /// <see cref="SendReplyCommandRecorded(Radio, ReplyHandler, string, string, out bool)"/>
    /// for a drive whose transverter's FlexLib cache follows the radio's
    /// acknowledged word (#1444, repair round thirteen, Codex's sixteenth
    /// recheck, blocking 1): <paramref name="driveCacheFollows"/>, the typed
    /// road's transverter (<see cref="WriteTransverterDrive"/>).
    /// </summary>
    /// <remarks>
    /// After each change this command makes to its connection's drive book,
    /// its reply (accepted or refused) and its withdrawal, the cache is moved
    /// to that book's last word when they differ (<see cref="FollowDriveCache"/>),
    /// whatever else is pending. Round twelve moved it from the typed road's
    /// own reply handler, only when the acceptance was the last word with
    /// nothing pending, and read the book of a connection it captured apart
    /// from this one: an accepted +5 followed by a refused +7 left the cache,
    /// so Home and the Power dialog, at the old value. Here the book is the one
    /// this command was recorded on, and the transverter the one it was
    /// written to.
    /// </remarks>
    internal static int SendReplyCommandRecorded(Radio radio, ReplyHandler handler, string command, string road, out bool written,
        Xvtr? driveCacheFollows)
    {
        // Inside a pinned step, the step's pin's connection: the one the bytes
        // can go to (repair round fourteen, a narrow item of rounds twelve and
        // thirteen). Read before the send otherwise, and the own pin below holds
        // the write to it.
        var connection = t_stepPin?.Connection ?? radio.CurrentCommandConnection;
        int driveIndex = -1;
        long drive = 0;
        if (CheckPowerClaim.PowerRoute.Classify(command) is { Drive: double dbm, DriveIndex: int xvtr })
        {
            driveIndex = xvtr;
            drive = TransverterDriveEvidence.Writing(connection, xvtr, dbm, road);
        }
        // The cache that follows this drive's book: only the transverter the
        // drive was written to, and only when there is a book to follow.
        Xvtr? follows = drive != 0 && driveCacheFollows != null && driveCacheFollows.Index == driveIndex ? driveCacheFollows : null;
        long tune = SliceTuneEvidence.ParseTune(command, out int slice, out double mhz)
            ? SliceTuneEvidence.Writing(connection, slice, mhz, road) : 0;
        // A memory recall's destination band is unknown until it is settled (Step 4).
        long recall = SliceTuneEvidence.ParseRecall(command, out int memory)
            ? SliceTuneEvidence.RecallWriting(connection, memory, road) : 0;
        if (drive == 0 && tune == 0 && recall == 0)
        {
            // No evidence to keep, so no pin: sent as it always was. The flag is
            // FlexLib's sequence here, which no caller of this path reads.
            int plain = radio.SendReplyCommand(handler, command);
            written = plain != 0;
            return plain;
        }
        ReplyHandler send = (seq, code, text) =>
        {
            TransverterDriveEvidence.Answered(connection, drive, code == 0);
            if (follows != null) FollowDriveCache(radio, connection, follows, driveIndex);
            SliceTuneEvidence.Answered(connection, slice, tune, code == 0, text);
            SliceTuneEvidence.RecallAnswered(connection, recall, code == 0);
            handler?.Invoke(seq, code, text);
        };
        // The pinned step's pin when this runs in one (as WriteOwnOff and
        // SetMicInputTracked read it), else a pin of its own: never one nested
        // inside the step's, which would skip that pin's questions.
        var outer = t_stepPin;
        using var own = outer == null && connection != null ? CommandWritePin.Pin(connection) : null;
        var pin = outer ?? own;
        int writtenBefore = pin?.Written ?? 0;
        // Repair round thirteen, Step 3: what tells a refusal before the writer
        // from a writer that failed. Admission (CommandWritePin.Admitted) counts
        // after every question before the gate; a question at the bytes, asked
        // after it, is counted by the pinned step that asks it.
        int admittedBefore = pin?.Admitted ?? 0;
        var bytesRefusals = outer != null ? t_stepBytesRefusals : null;
        int bytesRefusalsBefore = bytesRefusals?.Value ?? 0;
        long doneAt = 0;
        var chained = pin?.OnWritten;
        if (pin != null)
            pin.OnWritten = () =>
            {
                // The moment the writer returned, in the evidence's own order: a
                // report arriving after it is after this command's bytes.
                if (doneAt == 0) doneAt = EvidenceOrder.Next();
                chained?.Invoke();
            };
        int sequence = 0;
        string? refused = null;
        // The drive's own token travels to its own line's admission (repair
        // round sixteen, Codex's nineteenth recheck): the entry just recorded is
        // never evidence for the line that recorded it. The authority already
        // granted on this thread (a check's own write) is carried inside.
        using var ownRecord = drive != 0 ? CommandWriteAuthority.Grant(new RecordedLine(CommandWriteAuthority.Current, command, drive)) : null;
        try { sequence = radio.SendReplyCommand(send, command, out refused); }
        finally
        {
            if (pin != null) pin.OnWritten = chained;
            written = pin != null && pin.Written > writtenBefore;
            // Admitted, not written, and no question at the bytes said no: the
            // writer was called and failed or threw. Its bytes may have gone.
            // FlexLib now says so itself (repair round fourteen, MIGRATION.md
            // item 35): a line refused before any byte went, by a pin or by the
            // hold at the bytes, returns its reason, and is never uncertain.
            bool uncertain = !written && refused == null && pin != null && pin.Admitted > admittedBefore
                && (bytesRefusals?.Value ?? 0) == bytesRefusalsBefore;
            if (uncertain)
                Tracing.TraceLine("Check power evidence: '" + command + "' (" + road + ") failed at its writer (" + (pin!.Refusal ?? "no reason")
                    + "); kept as written until its reply or the connection changes", System.Diagnostics.TraceLevel.Warning);
            if (written || uncertain)
            {
                if (doneAt == 0) doneAt = EvidenceOrder.Next();
                TransverterDriveEvidence.WriteReturned(connection, drive, doneAt);
                SliceTuneEvidence.WriteReturned(connection, slice, tune, doneAt);
                SliceTuneEvidence.RecallWriteReturned(connection, recall, doneAt);
            }
            else
            {
                TransverterDriveEvidence.Withdrawn(connection, drive);
                if (follows != null) FollowDriveCache(radio, connection, follows, driveIndex);
                SliceTuneEvidence.Withdrawn(connection, slice, tune);
                SliceTuneEvidence.RecallWithdrawn(connection, recall);
            }
        }
        return sequence;
    }

    /// <summary>
    /// Hold <paramref name="claim"/> to the check's <paramref name="promise"/>
    /// (#1444, repair round three): null when the power the radio accepted keeps
    /// it and the claim still holds; otherwise why nothing may key on it. A
    /// broken promise breaks the claim for good.
    /// </summary>
    public string? CheckPowerKeepsPromise(CheckPowerClaim? claim, AudioCheckPowerPromise promise)
    {
        if (claim == null) return "no power the radio accepted is held for the check";
        // The promise is in watts; the claim holds a setting. Turned into
        // settings on this radio's scale in the one place (#1444, repair round four).
        var scale = CurrentPowerScale();
        claim.Promise(AudioCheckPowerRule.Settings(promise, scale), promise + " on " + scale.Source);
        return CheckPowerClaimRefusal(claim);
    }

    // What a 0 to 100 power setting means on this radio, for an Audio Check's
    // promise (#1444, repair round four), is lane B's CurrentPowerScale(): the
    // model's scale, raised only by a maximum the radio reported after a change
    // event (FlexBase.PowerHold.cs). Sprint 49's own CheckPowerScale and its
    // Radios/PowerScale.cs were folded onto it at the merge into main, as their
    // merge note asked.

    /// <summary>
    /// The 1 W the current Loopback arrangement (the Loopback Check's or an off-air
    /// take's) had accepted, bound to the session's key the way a check's own
    /// power is. Null when no arrangement holds one.
    /// </summary>
    /// <summary>
    /// The key's own answer, for a check that must not confirm a key the
    /// transport withheld (#1444, repair round three): true once
    /// <paramref name="key"/>'s ON has really been written (it may already be
    /// off again); false when it never went out (withheld at the bytes, dropped,
    /// refused before it was queued: a null key), or when it has not been
    /// written within <see cref="CheckKeySettleWait"/>. Never throws.
    /// </summary>
    /// <remarks>
    /// The withholding is decided HERE, in this client, at the transport's write
    /// gate, so the queued key's own record is definitive and arrives within one
    /// pass of the command loop; waiting for the radio's keyed report instead
    /// would add a round trip and confuse a withheld key with one the radio itself
    /// refused, which the check already handles as the radio not keying. A key
    /// still unwritten at the bound is answered false, so nothing is confirmed;
    /// if it is written later, the check's own release follows it in the same
    /// queue, and it carries the power the claim still held at its bytes.
    /// </remarks>
    /// <remarks>
    /// <para>
    /// <b>A key given up on is revoked (repair round four).</b> At the bound, a
    /// key bound to a power claim that has not reached its bytes is revoked
    /// (<see cref="CheckPowerClaim.RevokeKey"/>), in one step with the key's own
    /// question at the bytes, so it can never be written after the check has
    /// refused: Codex's seventh recheck held the write gate past the bound with
    /// the operator's Dummy Load engaged (no put-back to break the claim), and
    /// the key went out after the refusal. A key already committed at its bytes
    /// has its write under way; it is given one more bound to finish, and if it
    /// still has not, the answer is false and the check's own release follows
    /// it in the same queue.
    /// </para>
    /// </remarks>
    public async System.Threading.Tasks.Task<bool> OwnKeyWrittenAsync(OwnKey? key)
    {
        if (key == null) return false;
        long deadline = Environment.TickCount64 + (long)CheckKeySettleWait.TotalMilliseconds;
        bool extended = false;
        using var wake = new SemaphoreSlim(0);
        Action onKey = () => { try { wake.Release(); } catch (ObjectDisposedException) { } };
        OwnKeyChanged += onKey;
        try
        {
            while (true)
            {
                int state = key.State;
                if (state == OwnKey.OnWritten || state == OwnKey.OffWritten) return true;
                if (state == OwnKey.NeverWentState) return false;
                long left = deadline - Environment.TickCount64;
                if (left <= 0)
                {
                    if (KeyPowerClaimOf(key) is { } claim)
                    {
                        if (claim.RevokeKey("the check stopped waiting for its key after "
                                + CheckKeySettleWait.TotalMilliseconds + " ms"))
                        {
                            Tracing.TraceLine("Check key: not written within " + CheckKeySettleWait.TotalMilliseconds
                                + " ms; revoked, so it is never written now, and not confirmed", System.Diagnostics.TraceLevel.Warning);
                            return false;
                        }
                        if (!extended)
                        {
                            extended = true;
                            deadline = Environment.TickCount64 + (long)CheckKeySettleWait.TotalMilliseconds;
                            Tracing.TraceLine("Check key: committed at its bytes when the wait ended, so its write is under way;"
                                + " waiting one more bound for it", System.Diagnostics.TraceLevel.Warning);
                            continue;
                        }
                    }
                    Tracing.TraceLine("Check key: not written within " + CheckKeySettleWait.TotalMilliseconds
                        + " ms, so it is not confirmed", System.Diagnostics.TraceLevel.Warning);
                    return false;
                }
                await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Min(left, 250))).ConfigureAwait(false);
            }
        }
        finally { OwnKeyChanged -= onKey; }
    }

    // Each check key's power claim (repair round four), for the wait that gives
    // up on it to revoke it. Weak, so a key nobody holds takes its entry with it.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OwnKey, CheckPowerClaim> s_keyClaims = new();

    private static void NoteKeyPowerClaim(OwnKey key, CheckPowerClaim claim)
    {
        s_keyClaims.AddOrUpdate(key, claim);
        // The hold at the bytes (repair round fourteen), and the claim's rosters
        // held for the key's whole life (repair round fifteen).
        AddCheckKeyThatMayHold(key, claim);
    }

    private static CheckPowerClaim? KeyPowerClaimOf(OwnKey key) => s_keyClaims.TryGetValue(key, out var claim) ? claim : null;

    /// <summary>
    /// The radio's answer to a check's raw <c>xmit 1</c> (repair round four):
    /// recorded on the key (repair round five), where
    /// <see cref="OwnKeyConfirmedAsync"/> reads it. A non-zero answer is the
    /// radio refusing to key, and the check refuses with it.
    /// </summary>
    private ReplyHandler CheckKeyReply(string what, OwnKey key) => (seq, code, text) =>
    {
        Tracing.TraceLine("TransmitWork: " + what + ": the radio answered the check's xmit 1 (" + seq + ") with "
            + code.ToString("X8", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(text) ? "" : " " + text),
            code == 0 ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);
        key.NoteReply(code);
        RaiseOwnKeyChanged();
    };

    /// <summary>
    /// "Transmitting" is said only on the radio's own report (#1444, repair
    /// round five; #1419, ruled by Noel 2026-12-16 13:59): true once
    /// <paramref name="key"/>'s ON went out, the radio answered its
    /// <c>xmit 1</c> with 0 (when it was sent with a reply), and the radio has
    /// reported <c>TRANSMITTING</c> on the connection the key went out on,
    /// after it went out (<see cref="InterlockReports.TransmittingReportedSince"/>).
    /// False at once for a non-zero answer or a key that never went out; false
    /// when that has not happened within <see cref="CheckKeyConfirmWait"/>.
    /// Never throws. Asked after <see cref="OwnKeyWrittenAsync"/>.
    /// </summary>
    /// <remarks>
    /// A false answer is a refusal: the check lets its own keying go, which
    /// writes the OFF (forced, as every check key's is), and puts back what it
    /// changed. <c>PTT_REQUESTED</c> never confirms: FlexLib's Mox and the
    /// rig's <see cref="Transmit"/> rise on that request, before anything is
    /// transmitted, which is why neither is asked here.
    /// </remarks>
    public async System.Threading.Tasks.Task<bool> OwnKeyConfirmedAsync(OwnKey? key)
    {
        if (key == null) return false;
        long deadline = Environment.TickCount64 + (long)CheckKeyConfirmWait.TotalMilliseconds;
        using var wake = new SemaphoreSlim(0);
        Action onKey = () => { try { wake.Release(); } catch (ObjectDisposedException) { } };
        Action<CommandConnection> onReport = _ => onKey();
        OwnKeyChanged += onKey;
        InterlockReports.Reported += onReport;
        try
        {
            while (true)
            {
                int state = key.State;
                if (state == OwnKey.NeverWentState)
                {
                    Tracing.TraceLine("Check key: never went out, so the radio cannot report it transmitting", System.Diagnostics.TraceLevel.Warning);
                    return false;
                }
                if (key.Reply is uint code && code != 0)
                {
                    Tracing.TraceLine("Check key: the radio answered its xmit 1 with " + code.ToString("X8", CultureInfo.InvariantCulture)
                        + ", a refusal; not confirmed", System.Diagnostics.TraceLevel.Warning);
                    return false;
                }
                // The mark is a check key's bytes (repair round eleven). With an
                // earlier carrier not reported ended then, a TRANSMITTING after
                // the mark may be that carrier's late report; only one after a
                // receive after the mark is this key's.
                long mark = key.ConfirmMark;
                if (state != OwnKey.Asked && mark >= 0 && (!key.ExpectsReply || key.Reply == 0)
                    && (key.EarlierReportsMayFollow
                        ? InterlockReports.TransmittingAfterReceiveSince(key.Connection, mark, OwnClientHandle)
                        : InterlockReports.TransmittingReportedSince(key.Connection, mark, OwnClientHandle)))
                    return true;
                long left = deadline - Environment.TickCount64;
                if (left <= 0)
                {
                    Tracing.TraceLine("Check key: the radio did not report TRANSMITTING within "
                        + CheckKeyConfirmWait.TotalMilliseconds + " ms of the key"
                        + (key.ExpectsReply && key.Reply == null ? " (nor answered its xmit 1)" : "")
                        + "; not confirmed", System.Diagnostics.TraceLevel.Warning);
                    return false;
                }
                await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Min(left, 100))).ConfigureAwait(false);
            }
        }
        finally
        {
            OwnKeyChanged -= onKey;
            InterlockReports.Reported -= onReport;
        }
    }

    /// <summary>
    /// How long a check waits for the radio to report its key transmitting
    /// (repair round five). The ruling measured about 0.1 s on a LAN; a
    /// SmartLink round trip can take several times that, and lane A chose
    /// 1.5 s. Three seconds is the app's own long-standing bound for "the
    /// radio did not key" (the check's keyed tick), so a radio that answers
    /// slower than that was already reported as not keying.
    /// </summary>
    internal TimeSpan CheckKeyConfirmWait { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>How long a check waits for its queued key to be written or withheld (repair round three).</summary>
    internal TimeSpan CheckKeySettleWait { get; set; } = TimeSpan.FromSeconds(5);

    public CheckPowerClaim? LoopbackPowerClaim => Volatile.Read(ref _lbPowerClaim);

    private CheckPowerClaim? _lbPowerClaim;

    /// <summary>Hold <paramref name="claim"/> as the arrangement's, releasing the one it replaces.</summary>
    private void HoldLoopbackPowerClaim(CheckPowerClaim? claim) =>
        Interlocked.Exchange(ref _lbPowerClaim, claim)?.ReleaseUnlessTaken();

    /// <summary>
    /// A claim for a power the arrangement confirmed by a raw command and its own
    /// reply (the off-air take's 1 W): opened once the radio has accepted it, and
    /// armed at once, since FlexLib's cache never saw the raw write.
    /// </summary>
    /// <summary>The off-air take's claim's name, by which its stop and its rollback find it (repair round three).</summary>
    private const string OffAirPowerClaimName = "off-air take: 1 W";

    /// <summary>
    /// The off-air take stopped, or its start was rolled back (#1444, repair
    /// round three): the 1 W claim its arrangement holds is let go, unsubscribed,
    /// and keys nothing more. Only the off-air take's own claim: a Loopback
    /// arrangement's claim held since is left alone. A claim its key has already
    /// taken is closed by that key.
    /// </summary>
    private void ReleaseOffAirPowerClaim(string why)
    {
        var held = Volatile.Read(ref _lbPowerClaim);
        if (held == null || held.Name != OffAirPowerClaimName) return;
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _lbPowerClaim, null, held), held)) return;
        held.ReleaseUnlessTaken();
        Tracing.TraceLine("Check power " + held.Name + ": released, " + why, System.Diagnostics.TraceLevel.Info);
    }

    /// <summary>
    /// What Loopback and the off-air take promise to key at: 1 W, or the
    /// nearest the radio allows, which is the lowest setting above zero, 1
    /// (#1444, repairs three and four). Held as a SETTING, not converted
    /// through the PA's scale, ONLY while the claim holds the transverter
    /// route on the radio's own word (repair round five,
    /// <see cref="CheckPowerClaim.RouteHeld"/>): on a transverter port
    /// (<c>txant=XVT...</c>) the setting is a fraction of the port's drive
    /// ceiling, not of the PA (see <see cref="AudioCheckPowerSettings.LowestStep"/>).
    /// With no route held, the 1 W is converted on the amplifier's scale
    /// (<see cref="UnroutedLoopbackPromise"/>).
    /// </summary>
    private static readonly AudioCheckPowerSettings LoopbackPowerPromise = AudioCheckPowerSettings.LowestStep;

    private const string LoopbackPowerPromiseWords = "1 W, the lowest step above zero, on the transverter port";

    /// <summary>
    /// The arrangements' 1 W with no transverter route held (repair round
    /// five): converted on this radio's amplifier scale like every other
    /// method's promise, so an Aurora, whose lowest step is about 5 W, has no
    /// setting that keeps it and the check refuses.
    /// </summary>
    private AudioCheckPowerSettings UnroutedLoopbackPromise =>
        AudioCheckPowerRule.Settings(new AudioCheckPowerPromise(1, 1), CurrentPowerScale());
}

public partial class FlexBase
{
    /// <summary>
    /// The Loopback arrangement is already up (#1444, repair round two): its 1 W
    /// was accepted for an earlier start, which is no evidence for this one. So the
    /// 1 W is asked for again, with its reply, on the connection the arrangement
    /// was made on, and this start goes ahead only on that fresh acceptance.
    /// </summary>
    private async System.Threading.Tasks.Task<bool> ReassertArrangedPowerAsync()
    {
        var radio = _lbArrangementRadio;
        var connection = _lbArrangementConnection;
        if (radio == null || !ReferenceEquals(theRadio, radio) || !radio.Connected
            || !ReferenceEquals(radio.CurrentCommandConnection, connection))
        {
            Tracing.TraceLine("StartLoopbackArrangement: arranged on a radio or connection that is no longer this one; not reused",
                System.Diagnostics.TraceLevel.Warning);
            return false;
        }
        // The route is asked for again too (repair round five): it may have
        // moved since the arrangement, and the 1 W means 1 W only on it.
        return await ArrangeRouteAndPowerAsync("loopback arranged already: 1 W again", radio, connection,
            SliceForTransmitSetting(), _lbArrangedTxAnt, rawPower: false).ConfigureAwait(false) == null;
    }

    /// <summary>
    /// The Loopback Check's 1 W, written with its reply (#1444, repair round two):
    /// true only when the radio accepted it, and then the arrangement holds that
    /// acceptance for the session's key. The setter writes it (so the power caps'
    /// own handling of the setter applies), as the app's own act, not the operator's.
    /// </summary>
    private async System.Threading.Tasks.Task<bool> ArrangeLoopbackPowerAsync(string name) =>
        await ArrangeRouteAndPowerAsync(name, theRadio, theRadio?.CurrentCommandConnection, null, null, rawPower: false)
            .ConfigureAwait(false) == null;

    /// <summary>
    /// The arrangement's transmit route and its 1 W, held in ONE claim from
    /// before either is written (#1444, repair round five), and held as the
    /// arrangement's for the session's key. Null when it stands; otherwise the
    /// arrangement's failure word: <c>tx-antenna-setup-unconfirmed</c> when the
    /// radio did not take the route (nothing more is written), or
    /// <c>rf-power-setup-unconfirmed</c> when it did not take the 1 W.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The route.</b> <paramref name="xvt"/> on <paramref name="tx"/> is
    /// written raw, with its reply, never through FlexLib's setter, which caches
    /// it and sends it with no reply (Codex's AU-520 sequence: a refused XVT
    /// selection still keyed setting 1 on ANT1). It is confirmed only by the
    /// radio's own slice report on the claim's connection after it accepted the
    /// write (<see cref="TransmitRouteReports"/>), asked for with a fresh
    /// <c>sub slice all</c>; whether the radio echoes a <c>txant</c> write to
    /// the writer is not measured, so the confirmation does not depend on it.
    /// </para>
    /// <para>
    /// <b>No route held</b> (no slice or port to route to, or the radio took
    /// the write and never reported it): the 1 W is converted on the
    /// amplifier's scale (<see cref="UnroutedLoopbackPromise"/>). On an Aurora
    /// no setting keeps it, so the power is not written and the claim is held
    /// broken: the session's key is refused at its admission, with round one's
    /// sentence.
    /// </para>
    /// <para>
    /// <b>The power.</b> Raw for the off-air take (<paramref name="rawPower"/>),
    /// through the setter for Loopback, as before; either way on the claim
    /// already open, which marks the report sequence at the send.
    /// </para>
    /// </remarks>
    private async System.Threading.Tasks.Task<string?> ArrangeRouteAndPowerAsync(string name, Radio? radio,
        CommandConnection? connection, Slice? tx, string? xvt, bool rawPower)
    {
        if (radio == null) { HoldLoopbackPowerClaim(null); return "rf-power-setup-unconfirmed"; }
        var claim = new CheckPowerClaim(this, radio, connection, name);
        try
        {
            if (tx != null && !string.IsNullOrEmpty(xvt))
            {
                if (await CheckRouteWriteAsync(claim, radio, connection, tx, xvt).ConfigureAwait(false) == RouteAnswer.Refused)
                {
                    claim.Close();
                    HoldLoopbackPowerClaim(null);
                    return "tx-antenna-setup-unconfirmed";
                }
            }
            else claim.RouteUnproven(tx == null ? "no transmit slice to route" : "no transverter port to route to");

            bool routed = claim.RouteHeld;
            var settings = routed ? LoopbackPowerPromise : UnroutedLoopbackPromise;
            string words = routed ? LoopbackPowerPromiseWords
                : "1 W on the amplifier's scale (" + CurrentPowerScale().Source + "), with no transverter route held";
            if (settings.IsEmpty)
            {
                // Nothing written: no setting keeps the promise here, and the
                // claim refuses the session's key at its admission.
                claim.Refuse("no setting of this radio keeps " + words);
                HoldLoopbackPowerClaim(claim);
                return null;
            }
            bool accepted = rawPower
                ? await RawCheckPowerAsync(claim, radio, connection, settings.Min, name).ConfigureAwait(false)
                : (await CheckPowerWriteAcceptedAsync(name, () =>
                    {
                        using (AppInitiatedSettingChanges()) XmitPower = settings.Min;
                    }, claim).ConfigureAwait(false)).Accepted;
            if (!accepted)
            {
                claim.Close();
                HoldLoopbackPowerClaim(null);
                return "rf-power-setup-unconfirmed";
            }
            claim.Promise(settings, words);
            HoldLoopbackPowerClaim(claim);
            return null;
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("Check power " + name + ": the route and power setup failed: " + ex.Message,
                System.Diagnostics.TraceLevel.Warning);
            claim.Close();
            HoldLoopbackPowerClaim(null);
            return "rf-power-setup-unconfirmed";
        }
    }

    private enum RouteAnswer { Held, Unproven, Refused }

    /// <summary>
    /// The check's transmit route, written raw with its reply on the claim's
    /// connection, then confirmed by the radio's own report (repair round
    /// five). Refused: the radio refused or never answered the write, or
    /// reported another antenna after accepting it. Unproven: it accepted and
    /// reported nothing for the slice within the wait.
    /// </summary>
    private async System.Threading.Tasks.Task<RouteAnswer> CheckRouteWriteAsync(CheckPowerClaim claim, Radio radio,
        CommandConnection? connection, Slice tx, string xvt)
    {
        string command = CheckPowerClaim.PowerRoute.TransmitAntennaCommand(tx.Index, xvt);
        var reply = new System.Threading.Tasks.TaskCompletionSource<uint>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        bool Live() => ReferenceEquals(theRadio, radio) && radio.Connected && ReferenceEquals(radio.CurrentCommandConnection, connection);
        await IqQueue(() =>
        {
            if (!Live() || !radio.SliceList.Contains(tx) || !mySlices.Contains(tx))
                throw new InvalidOperationException("loopback-connection-or-slice-changed");
            // The route is the claim's before its own notice, and the report
            // sequence is marked at the send.
            claim.RouteAsked(tx, xvt);
            int sent = SendReplyCommandNoticed(radio, (sequence, code, text) =>
            {
                Tracing.TraceLine("Check route " + claim.Name + ": reply " + sequence + " "
                    + code.ToString("X8", CultureInfo.InvariantCulture) + " " + text, System.Diagnostics.TraceLevel.Info);
                claim.RouteAnswered(code);
                reply.TrySetResult(code);
            }, command, "the check's transmit route");
            Tracing.TraceLine("Check route " + claim.Name + ": sent " + sent + " " + command, System.Diagnostics.TraceLevel.Info);
        }).ConfigureAwait(false);
        uint answer;
        using (var timeout = new CancellationTokenSource(ListenbackConfirmationWait))
        {
            try { answer = await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                claim.Refuse("the radio did not answer the check's transmit route " + command);
                return RouteAnswer.Refused;
            }
        }
        if (answer != 0 || claim.Broken != null) return RouteAnswer.Refused;
        if (claim.RouteHeld) return RouteAnswer.Held;
        // Its own word, freshly asked: the slices' status, whose txant for
        // this slice confirms the route or breaks the claim.
        await IqQueue(() =>
        {
            if (!Live()) throw new InvalidOperationException("loopback-connection-changed");
            radio.SendReplyCommand((sequence, code, text) =>
                Tracing.TraceLine("Check route " + claim.Name + ": readback reply " + sequence + " "
                    + code.ToString("X8", CultureInfo.InvariantCulture), System.Diagnostics.TraceLevel.Info), "sub slice all");
        }).ConfigureAwait(false);
        using (var timeout = new CancellationTokenSource(ListenbackConfirmationWait))
        {
            try { return await claim.RouteSettled.WaitAsync(timeout.Token).ConfigureAwait(false) ? RouteAnswer.Held : RouteAnswer.Refused; }
            catch (OperationCanceledException)
            {
                if (claim.Broken != null) return RouteAnswer.Refused;
                claim.RouteUnproven("the radio accepted " + command + " and reported no transmit antenna for slice "
                    + tx.Index.ToString(CultureInfo.InvariantCulture) + " after it");
                return RouteAnswer.Unproven;
            }
        }
    }

    /// <summary>
    /// The off-air take's raw 1 W on <paramref name="claim"/> (repair round
    /// five): marked at its send, accepted by its reply, then armed. True only
    /// when the radio accepted it and the claim still holds.
    /// </summary>
    /// <remarks>
    /// A raw command, so it passes the power ceiling where it is sent, as the
    /// setter does (#1161 repair 1, repair round 2 item 1; merged with Sprint
    /// 49): formed on the queue by <c>OffAirSetupPowerAtSend</c>, which also
    /// keeps the take's recovery record to the value sent, and the claim marks
    /// that same value.
    /// </remarks>
    private async System.Threading.Tasks.Task<bool> RawCheckPowerAsync(CheckPowerClaim claim, Radio radio,
        CommandConnection? connection, int setting, string purpose)
    {
        int sent = setting;
        if (!await LoopbackRadioCommandAsync(radio, connection, () =>
                {
                    sent = int.Parse(OffAirSetupPowerAtSend(setting), CultureInfo.InvariantCulture);
                    return "transmit set rfpower=" + sent.ToString(CultureInfo.InvariantCulture);
                }, "RF power setup",
                beforeSend: () => claim.OwnPowerSent(sent)).ConfigureAwait(false))
            return false;
        claim.Arm(readingMustAgree: false);
        if (CheckPowerClaimRefusal(claim) is { } broken)
        {
            Tracing.TraceLine("Check power " + purpose + ": NOT accepted, so nothing keys: " + broken, System.Diagnostics.TraceLevel.Warning);
            return false;
        }
        return true;
    }
}
