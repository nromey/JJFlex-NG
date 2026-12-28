#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

// ── A check holds the transmitter: no tune carrier starts (#1444, repair round seven) ──
//
// Codex's tenth recheck: a Low power check holding MOX could be overtaken by a
// tune carrier at the TUNE power, from Home's Tune button, the menu, Ctrl+Shift+T,
// the Fix tool's tune check or the antenna tuner, because only Check your
// audio's own window refused it. One gate at the rig now: every tune-carrier
// START is refused while a check is starting the transmitter or holds it, from
// its power claim opening to its key's off. Stopping is never refused.
//
// THE ONE QUESTION is CheckHoldingTransmitterWhy. Where it is asked, first of
// every refusal at each place:
//   the TxTune setter and the FlexTunerOn setter (FlexBase.cs), at the press;
//   EnqueueTuneWrite's queued ON (FlexBase.TuneAnswer.cs) and the tuner's queued
//   key and "atu start" (WriteAtuStartIfCurrent), at their run, silently;
//   TransmitKillSwitch.RaiseCarrier for a tune carrier (the Fix tool's tune
//   check), so its detail line carries the reason;
//   a raw tune start sent through SendReplyCommandNoticed, which is not sent;
//   and the operator's doors (ZeroPowerDoors.RefuseTunePress and
//   RefuseTunerStart in JJFlexWpf), ahead of the callsign and zero tune power
//   checks, so the check's refusal is the one said.

public partial class FlexBase
{
    /// <summary>
    /// Why an Audio Check is starting this rig's transmitter or holds it now,
    /// or null when none is (#1444, repair round seven). On the radio's current
    /// command connection only: a check's claim or key on a connection that has
    /// gone holds nothing on this one.
    /// </summary>
    /// <remarks>
    /// Two facts, either enough. A check's power claim is open on this rig and
    /// connection (from the claim opening at the check's start, through the
    /// off-air arrangement that holds one, until it is released or its key
    /// runs). Or a check's own key (it carried a power claim) is asked or on the
    /// air on this connection: its off not yet written, and the radio not yet
    /// reporting that key's carrier ended (repair round nine: the key object
    /// itself, never whichever key of ours is latest).
    /// </remarks>
    internal string? CheckHoldingTransmitterWhy()
    {
        var radio = theRadio;
        return radio == null ? null : CheckHoldingTransmitterWhyOn(radio, this);
    }

    /// <summary>
    /// <see cref="CheckHoldingTransmitterWhy"/> for <paramref name="radio"/>, as
    /// a raw send that knows only its radio asks it; <paramref name="rig"/> null
    /// asks for any rig on that radio.
    /// </summary>
    internal static string? CheckHoldingTransmitterWhyOn(Radio radio, FlexBase? rig)
    {
        object? connection;
        try { connection = radio.CurrentCommandConnection; }
        catch { return null; }
        if (connection == null) return null;
        foreach (var (_, why) in HoldsOn(radio, rig, connection)) return why;
        return null;
    }

    /// <summary>
    /// Every claim that holds the transmitter on <paramref name="radio"/> and
    /// <paramref name="connection"/> (of <paramref name="rig"/>, or any rig when
    /// null), with why it holds (repair round eight, factored from repair round
    /// seven's question so the hold and its rules read one list): every check's
    /// power claim still open, then every claim whose check's own key is asked or
    /// on the air, its off not yet written (repair round nine: that key, however
    /// many keys of ours came after it).
    /// </summary>
    private static System.Collections.Generic.IEnumerable<(CheckPowerClaim Claim, string Why)> HoldsOn(Radio radio, FlexBase? rig, object connection)
    {
        foreach (var claim in CheckPowerClaim.AllOpenOn(radio, rig, connection))
            yield return (claim, "the check's power claim " + claim.Name + " is open");
        foreach (var (key, keyClaim) in HeldKeyClaimsOn(radio, rig, connection))
            yield return (keyClaim, key.State == OwnKey.Asked ? "the check's own key is asked" : "the check's own key is on the air");
    }

    /// <summary>The check keys that still hold the transmitter on <paramref name="connection"/> (see <see cref="HoldsOn"/>).</summary>
    private static System.Collections.Generic.List<(OwnKey Key, CheckPowerClaim Claim)> HeldKeyClaimsOn(Radio radio, FlexBase? rig, object connection)
    {
        var held = new System.Collections.Generic.List<(OwnKey, CheckPowerClaim)>();
        foreach (var pair in (System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<OwnKey, CheckPowerClaim>>)s_keyClaims)
        {
            var key = pair.Key;
            var keyClaim = pair.Value;
            if (!ReferenceEquals(keyClaim.Radio, radio) || (rig != null && !ReferenceEquals(keyClaim.Rig, rig))) continue;
            if (!CheckKeyHolds(key, keyClaim, connection)) continue;
            held.Add((key, keyClaim));
        }
        return held;
    }

    /// <summary>
    /// Whether the check's own <paramref name="key"/> still holds the
    /// transmitter on <paramref name="connection"/> (#1444, repair round nine,
    /// Codex's twelfth recheck, blocking 2). Until this round the hold read only
    /// the rig's LATEST key of its own, so any later key record, even one that
    /// never went out, ended it while the check's carrier was still up.
    /// </summary>
    /// <remarks>
    /// <para>The hold follows the check's key object from its ask until one of:</para>
    /// <list type="bullet">
    /// <item>its own OFF is written (<see cref="OwnKey.NoteOffWritten"/>, through
    /// <c>NoteOwnOffWritten</c>): the check's release, the kill switch's drop
    /// (the same forced OFF) and teardown's own-carrier unkey all come here;</item>
    /// <item>it never went out (revoked at its run or its bytes, or refused there),
    /// settled <c>NeverWent</c>;</item>
    /// <item>the connection it was asked or written on is no longer the radio's
    /// current one (a drop, a teardown that ends the link, a reconnect);</item>
    /// <item>the radio reports, on that connection, this key's carrier ended: a
    /// receive report after a TRANSMITTING report of our software key since the
    /// key went out (<see cref="InterlockReports.CarrierEndedSince"/>).</item>
    /// </list>
    /// <para>An OFF whose write FAILS on the same connection ends nothing: the
    /// carrier may still be up, so the promise holds until a later OFF is written,
    /// the radio reports the carrier ended, or the connection changes. A key never
    /// confirmed transmitting whose OFF failed is therefore held until one of the
    /// first or the third, which refuses more than it must and never less.</para>
    /// </remarks>
    private static bool CheckKeyHolds(OwnKey key, CheckPowerClaim claim, object connection) =>
        CheckKeyHolds(key, claim, connection, record: true);

    /// <summary>
    /// <see cref="CheckKeyHolds(OwnKey, CheckPowerClaim, object)"/>, the one
    /// body; <paramref name="record"/> false asks it at the bytes (repair round
    /// fourteen), where an end the reports show is read and not recorded: the
    /// write gate may take no lock, and the next ordinary question records it.
    /// </summary>
    private static bool CheckKeyHolds(OwnKey key, CheckPowerClaim claim, object connection, bool record)
    {
        if (key.State is not (OwnKey.Asked or OwnKey.OnWritten)) return false;
        if (!ReferenceEquals(key.Connection ?? key.AskedOn, connection)) return false;
        // Terminal (repair round ten): once the radio has reported this key's
        // carrier ended, it stays ended, whatever transmits after it.
        if (s_checkCarrierEnded.TryGetValue(key, out _)) return false;
        // The end is read from the reports only when nothing before the key's
        // bytes can still be reported after them (repair round eleven): the
        // radio's interlock lines name no carrier, so with an earlier carrier of
        // ours not yet reported ended at the bytes, a TRANSMITTING and a receive
        // after the mark may be that carrier's late reports. Then the hold lasts
        // until the check's own OFF is written or the connection changes.
        if (key.State == OwnKey.OnWritten && key.ConfirmMark >= 0 && !key.EarlierReportsMayFollow
            && InterlockReports.CarrierEndedSince(key.Connection, key.ConfirmMark, claim.Rig.OwnClientHandle))
        {
            if (record) NoteCheckCarrierEnded(key, claim);
            return false;
        }
        return true;
    }

    // The check keys whose carrier the radio has reported ended (#1444, repair
    // round ten, Codex's thirteenth recheck, blocking 4a). Until this round the
    // end was re-derived from the connection's LATEST interlock record at every
    // question, so after a failed OFF, the radio's READY ended the hold, and the
    // next TRANSMITTING of ANY software key of ours (an ordinary key, keyed
    // after the check's carrier had fallen) brought it back: the record's last
    // report was a transmit again, and the old key read as on the air. The end
    // is recorded on the key, once established, and never undone.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OwnKey, object> s_checkCarrierEnded = new();

    // The check keys that may still hold (repair round eleven): added as a key
    // is bound to its claim. Retired at the key's own settlement (never went
    // out, OFF written: OwnKey calls RetireCheckKey), when its end is recorded,
    // and when its connection ends or is replaced (repair round twelve, Codex's
    // fifteenth recheck: until then only the next interlock report retired
    // one, so a failed key or a disconnect followed by silence rooted the key,
    // its claim, its rig and its radio for good). A report with no check key
    // about still returns at once. Only the early return reads it; the hold
    // itself still reads s_keyClaims.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<OwnKey, CheckPowerClaim> s_keysThatMayHold = new();

    /// <summary><paramref name="key"/> can hold no longer: out of the early-return set (repair round twelve).</summary>
    private static void RetireCheckKey(OwnKey? key)
    {
        if (key == null || s_keysThatMayHold.IsEmpty || !s_keysThatMayHold.TryRemove(key, out var claim)) return;
        PublishCommandLineKeys();
        // Its hold on the claim's rosters ends with it (repair round fifteen),
        // after the key set without it is published.
        claim.ReleaseRoster();
    }

    /// <summary>
    /// <paramref name="key"/> may hold for <paramref name="claim"/> (repair
    /// round fifteen): into the early-return set, holding the claim's rosters
    /// for as long as it stays there, so the question at the bytes reads a
    /// roster that follows the radio for the key's whole life. A key bound again
    /// to a claim releases its earlier hold.
    /// </summary>
    private static void AddCheckKeyThatMayHold(OwnKey key, CheckPowerClaim claim)
    {
        claim.AcquireRoster();
        while (true)
        {
            if (s_keysThatMayHold.TryAdd(key, claim)) break;
            if (s_keysThatMayHold.TryGetValue(key, out var earlier) && s_keysThatMayHold.TryUpdate(key, claim, earlier))
            {
                PublishCommandLineKeys();
                earlier.ReleaseRoster();
                return;
            }
        }
        PublishCommandLineKeys();
    }

    /// <summary>For tests: whether <paramref name="key"/> is still in the early-return set.</summary>
    internal static bool CheckKeyMayStillHoldForTests(OwnKey key) => s_keysThatMayHold.ContainsKey(key);

    /// <summary>
    /// A command connection changed state (repair round twelve): every check key
    /// whose connection has ended, or is no longer its radio's, is retired from
    /// the early-return set now, not at some later report that may never come.
    /// </summary>
    private static void RetireCheckKeysOffTheirConnection()
    {
        if (s_keysThatMayHold.IsEmpty) return;
        try
        {
            System.Collections.Generic.List<CheckPowerClaim>? retired = null;
            foreach (var pair in s_keysThatMayHold)
            {
                var key = pair.Key;
                var keyConnection = key.Connection ?? key.AskedOn;
                if (keyConnection == null) continue;
                if ((keyConnection.State == CommandConnectionState.Disconnected
                     || !ReferenceEquals(pair.Value.Radio?.CurrentCommandConnection, keyConnection))
                    && s_keysThatMayHold.TryRemove(key, out var claim))
                    (retired ??= new System.Collections.Generic.List<CheckPowerClaim>()).Add(claim);
            }
            PublishCommandLineKeys();
            // The retired keys' holds on their claims' rosters end at the
            // connection change (repair round fifteen), after the set is published.
            if (retired != null) foreach (var claim in retired) claim.ReleaseRoster();
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("CheckHold: retiring keys at a connection change threw: " + ex.Message, TraceLevel.Error);
        }
    }

    /// <summary>
    /// At a check key's bytes (repair rounds eleven and twelve): whether a report
    /// after the mark may still belong to an earlier carrier on
    /// <paramref name="connection"/>, and the mark itself, both from ONE record
    /// of the connection's reports (<see cref="InterlockReports.AtTheBytesOn"/>).
    /// True when that record was not settled (a report was being published
    /// between the reads), when an earlier key of ours there had not been
    /// reported ended by that record, when our own latest TUNE carrier
    /// (<paramref name="tune"/>) had not, or when the record's last report is
    /// not a recognised receive state. Memory only: asked under the transport's
    /// write gate.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Codex's fifteenth recheck, blocking 3: round eleven read the global
    /// sequence for the mark, then asked the predecessor and the latest report
    /// separately, so an earlier carrier's TRANSMITTING and READY parsed between
    /// the reads made the key look unambiguous with a mark from before them,
    /// and those two reports then ended the new key's hold as its own carrier
    /// began. The mark is now read AFTER the record, so a report already in the
    /// record is never after it, and one published between them is caught.
    /// </para>
    /// <para>
    /// Our own carrier history, key and tune both (Codex's probe
    /// <c>Round15_prior_tune_carriers_delayed_reports_must_not_end_the_check</c>):
    /// a tune carrier of ours not yet reported ended makes the key ambiguous.
    /// This attributes nothing to the tune: a TUNE-source report still never
    /// confirms or ends a software key (<c>OursTransmittingSince</c> asks SW).
    /// </para>
    /// </remarks>
    internal static bool CheckKeyEarlierReportsMayFollow(OwnKey key, OwnKey? tune, CommandConnection? connection, out long mark)
    {
        var at = InterlockReports.AtTheBytesOn(connection);
        mark = at.Mark;
        if (connection == null) return true;
        if (!at.Settled) return true;
        if (key.Previous?.WhyNotEndedAt(connection, at.Record) != null) return true;
        if (tune != null && !ReferenceEquals(tune, key) && tune.WhyNotEndedAt(connection, at.Record) != null) return true;
        return at.Record?.Last is { IsReceive: false };
    }

    private static void NoteCheckCarrierEnded(OwnKey key, CheckPowerClaim claim)
    {
        bool added;
        lock (s_checkCarrierEnded)
        {
            added = !s_checkCarrierEnded.TryGetValue(key, out _);
            if (added) s_checkCarrierEnded.Add(key, claim.Name);
        }
        // Its end recorded, it can hold no more (repair round twelve).
        RetireCheckKey(key);
        if (added)
            Tracing.TraceLine("CheckHold: check-carrier-ended (" + claim.Name + "): the radio reported the check key's carrier ended;"
                + " its hold is over for good", TraceLevel.Info);
    }

    /// <summary>
    /// An interlock report was recorded on <paramref name="connection"/>
    /// (repair round ten): every check key on the air there whose carrier it
    /// shows ended records that end now, at the report, so a later transmit of
    /// ours, reported before anything asks, cannot hide it.
    /// </summary>
    private static void NoteEndedCheckCarriers(CommandConnection connection)
    {
        // Every interlock report on every connection comes here, on the
        // transport's reader: with no check key that may hold, nothing to do
        // (repair round eleven).
        if (s_keysThatMayHold.IsEmpty) return;
        try
        {
            foreach (var pair in s_keysThatMayHold)
            {
                var key = pair.Key;
                // A key that can no longer hold leaves the set for good: never
                // went out, OFF written, its end recorded, or its connection no
                // longer the radio's (a key holds only on its own connection,
                // CheckKeyHolds), so the set keeps nothing alive past a reconnect.
                object keyConnection = key.Connection ?? key.AskedOn;
                if (key.State is not (OwnKey.Asked or OwnKey.OnWritten) || s_checkCarrierEnded.TryGetValue(key, out _)
                    || (keyConnection != null && !ReferenceEquals(pair.Value.Radio?.CurrentCommandConnection, keyConnection)))
                {
                    if (s_keysThatMayHold.TryRemove(key, out var retired))
                    {
                        PublishCommandLineKeys();
                        retired.ReleaseRoster();   // repair round fifteen
                    }
                    continue;
                }
                if (key.State == OwnKey.OnWritten && ReferenceEquals(key.Connection, connection))
                    CheckKeyHolds(key, pair.Value, connection);   // records the end when it is shown
            }
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("CheckHold: reading an interlock report threw: " + ex.Message, TraceLevel.Error);
        }
    }

    /// <summary>
    /// True while an Audio Check is starting this rig's transmitter or holds it
    /// (#1444, repair round seven): a tune carrier or the tuner is not started
    /// then. Reads only; says nothing.
    /// </summary>
    public bool CheckHoldsTransmitter => CheckHoldingTransmitterWhy() != null;

    // Files replace the microphone even on an existing carrier. Unlike
    // a key request, a join must also stay out between OFF and receive.
    // Read the same snapshots as command admission, including at play=1.
    internal bool CheckOwnsAudio()
    {
        object? connection;
        try { connection = theRadio?.CurrentCommandConnection; }
        catch { return false; }
        if (connection == null) return false;
        foreach (var claim in Volatile.Read(ref s_lineClaims))
            if (claim.IsOpen && ReferenceEquals(claim.Connection, connection)) return true;
        foreach (var pair in Volatile.Read(ref s_lineKeys))
            if (CheckKeyHolds(pair.Key, pair.Value, connection, record: false)) return true;
        var key = LatestOwnKey;
        while (key != null && key.State is OwnKey.Asked or OwnKey.NeverWentState) key = key.Previous;
        return key != null && ReferenceEquals(key.Connection, connection) && key.AwaitingCheckReceive
            && KeyPowerClaimOf(key) != null && !s_checkCarrierEnded.TryGetValue(key, out _);
    }

    private long _lastCheckHoldsSpokenMs;

    /// <summary>The sentence a refused tune start says while a check holds the transmitter.</summary>
    internal static string CheckHoldsTransmitterRefusal => Lexicon.Get("audio.tune.not_during_check");

    /// <summary>
    /// The rig's own refusal: true, traced and spoken (throttled, so a burst of
    /// presses says it once), when <paramref name="what"/> would start a tune
    /// carrier or the tuner while a check holds the transmitter. Asked only on
    /// the way ON, first of the setter's refusals.
    /// </summary>
    internal bool RefusedForCheckHoldingTransmitter(string what) => RefusedForCheckHoldingTransmitter(what, key: false);

    /// <summary>
    /// <see cref="RefusedForCheckHoldingTransmitter(string)"/>, for a MOX key
    /// when <paramref name="key"/> (#1444, repair round nine): the same sentence,
    /// keyed with the key refusal's subject.
    /// </summary>
    internal bool RefusedForCheckHoldingTransmitter(string what, bool key)
    {
        string? why = CheckHoldingTransmitterWhy();
        if (why == null) return false;
        Tracing.TraceLine("Refused while an Audio Check holds the transmitter (" + why + "): " + what, TraceLevel.Warning);
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastCheckHoldsSpokenMs) > 1500)
        {
            Interlocked.Exchange(ref _lastCheckHoldsSpokenMs, now);
            ScreenReaderOutput.Speak(CheckHoldsTransmitterRefusal, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: key ? Speech.SpeechSubject.TransmitKeyRefused : Speech.SpeechSubject.TuneRefused);
        }
        return true;
    }

    /// <summary>The same question at a queued tune write's run, traced and not spoken: it was asked for before the check began.</summary>
    internal bool CheckHoldsTransmitterSilently(string what)
    {
        string? why = CheckHoldingTransmitterWhy();
        if (why == null) return false;
        Tracing.TraceLine("Held at its run while an Audio Check holds the transmitter (" + why + "): " + what, TraceLevel.Warning);
        return true;
    }

    /// <summary>
    /// A raw command that starts a tune carrier or a tuner: <c>transmit tune 1</c>
    /// (or <c>on</c>, <c>true</c>, or the <c>=</c> form), <c>atu start</c>
    /// (#1444, repair round seven) and the TGXL's <c>tgxl autotune</c> (repair
    /// round fifteen). Read by FlexLib's one grammar (<see cref="CommandGrammar.Of"/>)
    /// since round fifteen: a start of the tune or tuner families, so
    /// <c>transmit tune 0</c> is a stop and never one, and an unreadable tune
    /// value is held rather than guessed.
    /// </summary>
    internal static bool IsRawTuneStart(string? command)
    {
        if (CommandGrammar.Of(command) != CarrierCommand.Start || command!.IndexOfAny(new[] { '\r', '\n' }) >= 0) return false;
        string first = command.TrimStart().Split(new[] { ' ', '\t', '=' }, 2)[0].ToLowerInvariant();
        return first is "transmit" or "atu" or "tgxl";
    }

    // ── The hold for the check's key's whole life (#1444, repair round eight) ──
    //
    // Codex's eleventh recheck: repair round seven stopped a tune carrier
    // overtaking a check, but Home's transmit power, the Dummy Load's release,
    // a profile load, the transmit antenna, the transmit slice and a
    // transverter's drive still went out while a check held the transmitter,
    // and the radio raised the power under a confirmed check. Now, from the
    // check's power claim opening until its key's off is written, every write
    // that would raise the power past the check's promise or move its route is
    // refused, at the one place each meets:
    //   a power or route command sent raw, at CheckPowerClaim.Notice (every
    //     CommandGoingOut, TransmitAntennaGoingOut, TransmitSliceGoingOut,
    //     SliceRemovalGoingOut and TransverterDriveGoingOut, and through them
    //     SendReplyCommandNoticed, LoadProfileOnRadio, DesignateTransmitSlice,
    //     CloseSliceNoticed, the transmit antenna and transverter drive
    //     setters' queued writes, and every restore write);
    //   a FlexLib setter write, at the setter (XmitPower, TunePower,
    //     DummyLoadMode, TXAntennaName, XvtrDrivePowerCentiDbm, TXVFO,
    //     ClearTransmitSlice) and again at its queued run.
    // Never refused: a write that lowers the transmit power or keeps it at or
    // under the promise, the check's own writes, every stop (the forced OFF,
    // the kill switch, transmit tune 0), and anything once the hold has ended.
    // The rules are CheckPowerClaim.HoldRefusal's.
    //
    // THE BACKSTOP: while a check holds the transmitter, a report off the
    // transport that breaks its promise (a transmit power above it) or moves
    // its route brings the check's key down at once (CheckHoldBackstop).

    /// <summary>
    /// Why <paramref name="change"/> must not go out on <paramref name="radio"/>
    /// now, because an Audio Check holds the transmitter there and the change
    /// would raise its power or move its route (repair round eight); null when it
    /// may. Traced with a reason code naming the setting. Says nothing.
    /// </summary>
    internal static string? CheckHoldRefusalOn(Radio radio, FlexBase? rig, CheckPowerClaim.PowerRoute.Change change,
        bool whateverItWrites, string what)
    {
        object? connection;
        try { connection = radio.CurrentCommandConnection; }
        catch { return null; }
        if (connection == null) return null;
        foreach (var (claim, why) in HoldsOn(radio, rig, connection))
        {
            if (claim.HoldRefusal(change, whateverItWrites) is not { } refused) continue;
            Tracing.TraceLine("CheckHold: refused " + CheckHoldReasonCode(change, whateverItWrites) + " (" + what + "): "
                + refused + ", while " + why, TraceLevel.Warning);
            return refused;
        }
        return null;
    }

    /// <summary>The trace's reason code for a refused change: the setting it would have changed.</summary>
    internal static string CheckHoldReasonCode(CheckPowerClaim.PowerRoute.Change change, bool whateverItWrites)
    {
        if (whateverItWrites) return "check-holds-transmitter-power-route";
        if (change.RouteSlice != null)
            return change.RouteRemoved ? "check-holds-transmitter-slice-removal"
                : change.RouteAnt != null ? "check-holds-transmitter-tx-antenna"
                : "check-holds-transmitter-transmit-slice";
        if (change.Other != null)
            return change.Other.Contains("profile", StringComparison.Ordinal) ? "check-holds-transmitter-profile"
                : change.Other.Contains("transverter", StringComparison.Ordinal) ? "check-holds-transmitter-transverter-drive"
                : change.Other.Contains("memory", StringComparison.Ordinal) ? "check-holds-transmitter-memory-recall"
                : change.Other.Contains("another band", StringComparison.Ordinal) ? "check-holds-transmitter-band-change"
                : change.Other.Contains("Dummy Load", StringComparison.Ordinal) ? "check-holds-transmitter-dummy-load-release"
                : "check-holds-transmitter-power-route";
        return change.Rf != null ? "check-holds-transmitter-rf-power" : "check-holds-transmitter-tune-power";
    }

    /// <summary>
    /// The refusal at a setter's ask (repair round eight): true when an Audio
    /// Check holding the transmitter refuses <paramref name="change"/>, which
    /// <paramref name="setting"/> would make. Traced; and when the change is the
    /// operator's (not the app's own, or the app carrying out the operator's
    /// command), said with the check's sentence, throttled like the tune
    /// refusal, and counted so the control that asked can show the radio's
    /// value again (<see cref="OperatorWriteRefusedByCheck"/>).
    /// </summary>
    /// <remarks>
    /// <b>S3 is Noel's open question, and this is its one place:</b> should a
    /// setting refused here be applied once the check ends? Today it is refused
    /// and not kept; nothing queues it. If he rules it kept, it is kept here.
    /// </remarks>
    internal bool RefusedWhileCheckHolds(string setting, CheckPowerClaim.PowerRoute.Change change)
    {
        var radio = theRadio;
        if (radio == null) return false;
        if (CheckHoldRefusalOn(radio, this, change, false, setting) is null) return false;
        t_checkHoldRefusals++;
        bool operators = _operatorChoseSettingDepth > 0 || _appInitiatedSettingDepth == 0;
        if (operators) SayCheckHoldRefusal();
        return true;
    }

    /// <summary>The same question at a setter's queued run, silent: the write was asked before the check held the transmitter.</summary>
    internal bool HeldAtRunWhileCheckHolds(string setting, CheckPowerClaim.PowerRoute.Change change)
    {
        var radio = theRadio;
        return radio != null && CheckHoldRefusalOn(radio, this, change, false, setting + ", at its queued run") != null;
    }

    /// <summary>The change a <paramref name="type"/> profile load makes, as its notice classifies it.</summary>
    internal static CheckPowerClaim.PowerRoute.Change ProfileLoadChange(ProfileTypes type) =>
        new(null, null, "a " + (type == ProfileTypes.tx ? "tx" : type.ToString()) + " profile load");

    private void SayCheckHoldRefusal()
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastCheckHoldsSpokenMs) <= 1500) return;
        Interlocked.Exchange(ref _lastCheckHoldsSpokenMs, now);
        ScreenReaderOutput.Speak(CheckHoldsTransmitterRefusal, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
            subject: Speech.SpeechSubject.CheckHoldRefused);
    }

    // Refusals made on this thread (repair round eight): how a control learns
    // that the setter it just assigned was refused.
    [ThreadStatic] private static int t_checkHoldRefusals;

    /// <summary>
    /// Run the operator's <paramref name="write"/> (a setter assignment) and say
    /// whether an Audio Check holding the transmitter refused it (#1444, repair
    /// round eight). When it did, the refusal has already been said and traced;
    /// the caller shows the radio's own value again. For JJFlexWpf's controls.
    /// </summary>
    public bool OperatorWriteRefusedByCheck(Action write)
    {
        int before = t_checkHoldRefusals;
        write();
        return t_checkHoldRefusals != before;
    }

    // ── The backstop (#1444, repair round eight) ──
    //
    // Whatever this app refuses, the radio can still raise the power or move
    // the route under a check: another client, the front panel, a profile a
    // remote tool loads. So while a check's key holds the transmitter, this
    // connection's own transmit and slice reports (never FlexLib's cache, never
    // Mox or TXTune read as ours) are read against its promise, and a report
    // that breaks it brings the check's key down at once: revoked before its
    // bytes when it has not reached them, else the forced OFF the kill switch
    // uses. Nothing new is said; the check's own ending follows the carrier's
    // fall (see the report's WORDS ITEMS).

    private static int s_backstopInstalled;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OwnKey, object> s_backstopFired = new();

    /// <summary>Install the backstop once, the first time a check's power claim opens.</summary>
    internal static void EnsureCheckHoldBackstop()
    {
        if (Interlocked.Exchange(ref s_backstopInstalled, 1) == 1) return;
        TransmitPowerReports.Reported += (connection, report) =>
            BackstopRead(connection, claim => claim.BackstopPowerRefusal(report));
        TransmitRouteReports.Reported += (connection, report) =>
            BackstopRead(connection, claim => claim.BackstopRouteRefusal(report));
        // A check key's end, recorded at the report that shows it (repair round ten).
        InterlockReports.Reported += NoteEndedCheckCarriers;
        // And retired when its connection ends or is replaced (repair round twelve).
        InterlockReports.ConnectionChanged += _ => RetireCheckKeysOffTheirConnection();
    }

    private static void BackstopRead(CommandConnection connection, Func<CheckPowerClaim, string?> breaks)
    {
        try
        {
            foreach (var pair in (System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<OwnKey, CheckPowerClaim>>)s_keyClaims)
            {
                var key = pair.Key;
                var claim = pair.Value;
                // The check's own key, however many keys of ours came after it
                // (repair round nine, blocking 2), on this connection.
                if (!CheckKeyHolds(key, claim, connection)) continue;
                if (breaks(claim) is not { } why) continue;
                ForceCheckKeyDown(key, claim, why);
            }
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("CheckHold backstop: reading a report threw: " + ex.Message, TraceLevel.Error);
        }
    }

    /// <summary>
    /// The radio reported the check's promise broken while its key holds the
    /// transmitter: the key comes down now. Once per key.
    /// </summary>
    private static void ForceCheckKeyDown(OwnKey key, CheckPowerClaim claim, string why)
    {
        lock (s_backstopFired)
        {
            if (s_backstopFired.TryGetValue(key, out _)) return;
            s_backstopFired.Add(key, why);
        }
        if (key.State == OwnKey.Asked && claim.RevokeKey("the backstop: " + why))
        {
            Tracing.TraceLine("CheckHold backstop: check-key-revoked-promise-broken (" + claim.Name + "): " + why
                + "; the check's key had not reached its bytes, and now never will", TraceLevel.Warning);
            return;
        }
        Tracing.TraceLine("CheckHold backstop: check-key-forced-off-promise-broken (" + claim.Name + "): " + why
            + "; the check's key is brought down by the forced OFF", TraceLevel.Warning);
        claim.Rig.Transmit = false;
    }
}

