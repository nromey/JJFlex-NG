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
    // The last transport report before the claim opened (repair round four):
    // only later ones are the radio's word about this claim.
    private readonly long _reportMark;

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
        _tune = radio.TunePower;
        // The radio's own reports, off the transport (repair round four): the
        // hook is the one the interlock record already has; installed here too,
        // so a claim never opens on a radio nobody is listening to.
        InterlockReports.Watch(radio);
        _reportMark = TransmitPowerReports.Sequence;
        lock (s_live) s_live.Add(this);
        rig.AppInitiatedRadioSettingWritten += _onAppWrite;
        rig.OperatorChangedRadioSetting += _onOperatorWrite;
        radio.PropertyChanged += _onReport;
        TransmitPowerReports.Reported += _onRadioReport;
    }

    /// <summary>The writes the check makes on this thread from now until <see cref="EndOwnWrites"/> are its own: they set what the claim holds.</summary>
    internal void BeginOwnWrites() { lock (_gate) _collectingThread = Environment.CurrentManagedThreadId; }

    internal void EndOwnWrites() { lock (_gate) _collectingThread = 0; }

    /// <summary>For a power the check confirmed by a raw command, which no setter saw.</summary>
    internal void Hold(int watts) { lock (_gate) { _rf = watts; _rfUnseen = false; } }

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
    internal static void CommandGoingOut(Radio? radio, string? command, string route, bool whateverItWrites = false) =>
        Notice(radio, command, null, route, whateverItWrites);

    /// <summary>
    /// A transverter's drive is about to be sent through FlexLib's setter
    /// (#1444, repair round four): a drive change is a power change, and breaks
    /// every check's power claim on <paramref name="radio"/>. Typed, so it
    /// cannot be mistyped: the change is <see cref="PowerRoute.TransverterDrive"/>
    /// whatever the text; the text is FlexLib's own shape
    /// (<see cref="PowerRoute.TransverterDriveCommand"/>), for the trace.
    /// </summary>
    internal static void TransverterDriveGoingOut(Radio? radio, int index, double dbm, string route) =>
        Notice(radio, PowerRoute.TransverterDriveCommand(index, dbm), PowerRoute.TransverterDrive, route, false);

    /// <summary>
    /// For tests only (#1444, repair round four): each power notice as it is
    /// given, with the radio, the command and its classification (null when
    /// the command is not a power route), so a test can hold it to the command
    /// the path really writes. Never set in production.
    /// </summary>
    internal static Action<Radio, string, PowerRoute.Change?>? NoticeSeen;

    private static void Notice(Radio? radio, string? command, PowerRoute.Change? typed, string route, bool whateverItWrites)
    {
        if (radio == null || string.IsNullOrWhiteSpace(command)) return;
        try
        {
            var change = typed ?? PowerRoute.Classify(command);
            NoticeSeen?.Invoke(radio, command.Trim(), change);
            if (change == null) return;
            CheckPowerClaim[] live;
            lock (s_live) live = s_live.FindAll(c => ReferenceEquals(c.Radio, radio)).ToArray();
            foreach (var claim in live) claim.OnCommandGoingOut(change.Value, command.Trim(), route, whateverItWrites);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("Check power: a power route's notice threw: " + ex.Message, System.Diagnostics.TraceLevel.Error);
        }
    }

    private void OnCommandGoingOut(PowerRoute.Change change, string command, string route, bool whateverItWrites)
    {
        lock (_gate)
        {
            if (_state == 2) return;
            if (!whateverItWrites && change.Other == null)
            {
                bool rfHeld = change.Rf == null || (!_rfUnseen && _rf == change.Rf);
                bool tuneHeld = change.Tune == null || _tune == change.Tune;
                if (rfHeld && tuneHeld) return;
            }
            BreakLocked("'" + command + "' was sent (" + route + ") after the check asked for its power");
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
        if (change == null || change.Value.Other != null) return false;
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
        internal readonly record struct Change(int? Rf, int? Tune, string? Other);

        /// <summary>A transverter's drive: a power change whatever it writes (repair round four).</summary>
        internal static readonly Change TransverterDrive = new(null, null, "a transverter's drive");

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
                return c.Contains("max_power=", StringComparison.Ordinal) ? TransverterDrive : null;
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
    }

    // The last transmit and tune power the RADIO reported on the claim's own
    // connection since the claim opened (repairs three and four), for an
    // "already set" answer to the check's own write. Set only from a status
    // line off the transport (OnRadioReport), never from FlexLib's cache.
    private int? _rfReported, _tuneReported;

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
            if (report.Tune is int tune) _tuneReported = tune;
            if (report.Rf is not int rf) return;
            _rfReported = rf;
            if (_state == 2 || !_armed || _rf == null) return;
            if (rf != _rf)
                BreakLocked("the radio reported transmit power " + rf.ToString(CultureInfo.InvariantCulture)
                    + ", not the " + _rf.Value.ToString(CultureInfo.InvariantCulture) + " it accepted for the check");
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

    private void BreakLocked(string why)
    {
        if (_broken != null) return;
        _broken = why;
        Tracing.TraceLine("Check power " + Name + ": the power the radio accepted no longer stands, so nothing keys on it: " + why,
            System.Diagnostics.TraceLevel.Warning);
    }

    /// <summary>Why the claim no longer holds by its own record, or null.</summary>
    internal string? Broken { get { lock (_gate) return _broken ?? (_state == 2 ? "the check's power claim was released" : null); } }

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
        Volatile.Read(ref _broken) ?? (Volatile.Read(ref _state) == 2 ? "the check's power claim was released" : null);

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

    /// <summary>The check's queued key takes the claim: from now only it closes it.</summary>
    internal bool TryTake() => Interlocked.CompareExchange(ref _state, 1, 0) == 0;

    /// <summary>Close it, unless a queued key has taken it (that key closes it when it runs).</summary>
    internal void ReleaseUnlessTaken()
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0) Unsubscribe();
    }

    /// <summary>Close it whoever holds it. Idempotent.</summary>
    internal void Close()
    {
        if (Interlocked.Exchange(ref _state, 2) != 2) Unsubscribe();
    }

    private void Unsubscribe()
    {
        lock (s_live) s_live.Remove(this);
        _rig.AppInitiatedRadioSettingWritten -= _onAppWrite;
        _rig.OperatorChangedRadioSetting -= _onOperatorWrite;
        Radio.PropertyChanged -= _onReport;
        TransmitPowerReports.Reported -= _onRadioReport;
    }
}

public partial class FlexBase
{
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
    private void LoadProfileOnRadio(Radio radio, ProfileTypes type, string name)
    {
        string kind = type == ProfileTypes.tx ? "tx" : type.ToString();
        CheckPowerClaim.CommandGoingOut(radio, CheckPowerClaim.PowerRoute.ProfileLoadCommand(type, name),
            "the " + kind + " profile setter");
        switch (type)
        {
            case ProfileTypes.global: radio.ProfileGlobalSelection = name; break;
            case ProfileTypes.tx: using (OurPowerWrite()) radio.ProfileTXSelection = name; break;
            case ProfileTypes.mic: radio.ProfileMICSelection = name; break;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, "not a profile a check's power notice covers");
        }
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
        CheckPowerClaim.CommandGoingOut(radio, command, route, whateverItWrites);
        return radio.SendReplyCommand(handler, command);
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
        var scale = CheckPowerScale;
        claim.Promise(AudioCheckPowerRule.Settings(promise, scale), promise + " on " + scale.Source);
        return CheckPowerClaimRefusal(claim);
    }

    /// <summary>
    /// What a 0 to 100 power setting means on this radio, for an Audio Check's
    /// promise (#1444, repair round four): the MODEL's scale, 100 W, or an
    /// Aurora's 500 W (<see cref="PowerScale.For"/> with no reported maximum).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>No reported maximum on this branch, on purpose.</b> A reported
    /// maximum may only RAISE the model's, and every model in the table is
    /// already at its own (the 8600 reports 100; an AU-510 reports 500, its
    /// model's). Lane B (<c>junkbox/2026-12-15-power-caps</c>) owns the
    /// reading of the radio's report, only after a change event was seen
    /// (FlexLib's own value starts at a default of 100 that is not a report),
    /// and resets it with the connection. Building a second copy of that here
    /// would leave two answers to merge.
    /// </para>
    /// <para>
    /// <b>MERGE NOTE:</b> when lane B merges, this becomes lane B's
    /// <c>CurrentPowerScale()</c>, and <c>Radios/PowerScale.cs</c> is deleted
    /// in favour of lane B's <c>PowerCeiling.cs</c> (the duplicate type is the
    /// build error that says so).
    /// </para>
    /// </remarks>
    public PowerScale CheckPowerScale => PowerScale.For(RadioModel, null);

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

    private static void NoteKeyPowerClaim(OwnKey key, CheckPowerClaim claim) => s_keyClaims.AddOrUpdate(key, claim);

    private static CheckPowerClaim? KeyPowerClaimOf(OwnKey key) => s_keyClaims.TryGetValue(key, out var claim) ? claim : null;

    /// <summary>
    /// The radio's answer to a check's raw <c>xmit 1</c> (repair round four),
    /// for the trace only: whether the radio keys is its interlock report's to
    /// say, which is what raises FlexLib's Mox and our transmit edge.
    /// </summary>
    private static ReplyHandler CheckKeyReply(string what) => (seq, code, text) =>
        Tracing.TraceLine("TransmitWork: " + what + ": the radio answered the check's xmit 1 (" + seq + ") with "
            + code.ToString("X8", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(text) ? "" : " " + text),
            code == 0 ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);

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
    /// through the PA's scale: the arrangements transmit on a transverter
    /// port (<c>txant=XVT...</c>), where the setting is a fraction of the
    /// port's drive ceiling, not of the PA (see
    /// <see cref="AudioCheckPowerSettings.LowestStep"/>).
    /// </summary>
    private static readonly AudioCheckPowerSettings LoopbackPowerPromise = AudioCheckPowerSettings.LowestStep;

    private const string LoopbackPowerPromiseWords = "1 W, the lowest step above zero, on the transverter port";

    private CheckPowerClaim OpenAcceptedRawPowerClaim(string name, Radio radio, object? connection, int watts)
    {
        var claim = new CheckPowerClaim(this, radio, connection, name);
        claim.Hold(watts);
        claim.Arm(readingMustAgree: false);
        // The off-air take promises 1 W (#1444, repair round three).
        claim.Promise(LoopbackPowerPromise, LoopbackPowerPromiseWords);
        return claim;
    }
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
        return await ArrangeLoopbackPowerAsync("loopback arranged already: 1 W again").ConfigureAwait(false);
    }

    /// <summary>
    /// The Loopback Check's 1 W, written with its reply (#1444, repair round two):
    /// true only when the radio accepted it, and then the arrangement holds that
    /// acceptance for the session's key. The setter writes it (so the power caps'
    /// own handling of the setter applies), as the app's own act, not the operator's.
    /// </summary>
    private async System.Threading.Tasks.Task<bool> ArrangeLoopbackPowerAsync(string name)
    {
        var power = await CheckPowerWriteAcceptedAsync(name, () =>
        {
            using (AppInitiatedSettingChanges()) XmitPower = 1;
        }).ConfigureAwait(false);
        // Loopback promises 1 W (#1444, repair round three), held like a check's.
        if (power.Accepted) power.Claim?.Promise(LoopbackPowerPromise, LoopbackPowerPromiseWords);
        HoldLoopbackPowerClaim(power.Accepted ? power.Claim : null);
        return power.Accepted;
    }
}
