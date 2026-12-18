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
    /// runs). Or this rig's latest key of its own is a check's key (it carried a
    /// power claim) that is asked or on the air, its off not yet written.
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
        if (CheckPowerClaim.OpenOn(radio, rig, connection) is { } claim)
            return "the check's power claim " + claim.Name + " is open";
        foreach (var pair in (System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<OwnKey, CheckPowerClaim>>)s_keyClaims)
        {
            var key = pair.Key;
            var keyClaim = pair.Value;
            if (!ReferenceEquals(keyClaim.Radio, radio) || (rig != null && !ReferenceEquals(keyClaim.Rig, rig))) continue;
            // Only the rig's latest key of its own: a key after the check's has
            // taken the carrier over, or the check's has long ended.
            if (!ReferenceEquals(keyClaim.Rig.LatestOwnKey, key)) continue;
            if (key.State is not (OwnKey.Asked or OwnKey.OnWritten)) continue;
            if (!ReferenceEquals(key.Connection ?? key.AskedOn, connection)) continue;
            return key.State == OwnKey.Asked ? "the check's own key is asked" : "the check's own key is on the air";
        }
        return null;
    }

    /// <summary>
    /// True while an Audio Check is starting this rig's transmitter or holds it
    /// (#1444, repair round seven): a tune carrier or the tuner is not started
    /// then. Reads only; says nothing.
    /// </summary>
    public bool CheckHoldsTransmitter => CheckHoldingTransmitterWhy() != null;

    private long _lastCheckHoldsSpokenMs;

    /// <summary>The sentence a refused tune start says while a check holds the transmitter.</summary>
    internal static string CheckHoldsTransmitterRefusal => Lexicon.Get("audio.tune.not_during_check");

    /// <summary>
    /// The rig's own refusal: true, traced and spoken (throttled, so a burst of
    /// presses says it once), when <paramref name="what"/> would start a tune
    /// carrier or the tuner while a check holds the transmitter. Asked only on
    /// the way ON, first of the setter's refusals.
    /// </summary>
    internal bool RefusedForCheckHoldingTransmitter(string what)
    {
        string? why = CheckHoldingTransmitterWhy();
        if (why == null) return false;
        Tracing.TraceLine("Refused while an Audio Check holds the transmitter (" + why + "): " + what, TraceLevel.Warning);
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastCheckHoldsSpokenMs) > 1500)
        {
            Interlocked.Exchange(ref _lastCheckHoldsSpokenMs, now);
            ScreenReaderOutput.Speak(CheckHoldsTransmitterRefusal, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Speech.SpeechSubject.TuneRefused);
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
    /// A raw command that starts a tune carrier or the tuner: <c>transmit tune 1</c>
    /// (or <c>on</c>, <c>true</c>, or the <c>=</c> form) and <c>atu start</c>
    /// (#1444, repair round seven). <c>transmit tune 0</c> is a stop and never one.
    /// </summary>
    internal static bool IsRawTuneStart(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        string c = string.Join(' ', command.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (c == "atu start") return true;
        string? value = c.StartsWith("transmit tune ", StringComparison.Ordinal) ? c.Substring("transmit tune ".Length)
            : c.StartsWith("transmit tune=", StringComparison.Ordinal) ? c.Substring("transmit tune=".Length)
            : null;
        return value is "1" or "on" or "true";
    }
}
