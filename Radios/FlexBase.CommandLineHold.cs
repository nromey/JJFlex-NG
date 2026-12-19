#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

// The hold at the bytes (#1444, repair round fourteen, S4 Route A; MIGRATION.md
// item 35). Ruled by Noel 2026-12-18: "yes A, and it wouldn't be the only time
// we've fixed flexlib."
//
// Every command line FlexLib writes through its TCP or TLS adapter is asked ONE
// question under the adapter's write gate, immediately before its writer:
// CommandLineHoldRefusal. Until this round an Audio Check's hold was asked at
// each road's send and at its queued run, and a write already past those
// questions and waiting at the gate went out under a claim that opened while it
// waited (Codex's thirteenth recheck: Tune ON, the automatic tuner's start and a
// memory recall). Now nothing reaches the radio past the hold.
//
// The question reads only immutable snapshots published outside the gate: the
// claims that may hold (s_lineClaims, rewritten under CheckPowerClaim's list
// lock), the check keys that may hold (s_lineKeys, rewritten at each change of
// s_keysThatMayHold), each claim's rules and rosters (CheckPowerClaim.HoldRules),
// and the connection's evidence books. It takes no lock, does no I/O, speaks
// nothing and calls nothing back. With nothing that may hold, it returns at once.
public partial class FlexBase
{
    private static CheckPowerClaim[] s_lineClaims = Array.Empty<CheckPowerClaim>();
    private static KeyValuePair<OwnKey, CheckPowerClaim>[] s_lineKeys = Array.Empty<KeyValuePair<OwnKey, CheckPowerClaim>>();
    private static readonly object s_lineKeysSync = new();
    private static int s_lineHoldInstalled;

    /// <summary>
    /// The app's one registration of the line's admission (repair round
    /// fourteen): installed once, before any claim can hold. Also traces every
    /// line FlexLib reports not sent, after the gate.
    /// </summary>
    internal static void InstallCommandLineHold()
    {
        if (Interlocked.Exchange(ref s_lineHoldInstalled, 1) != 0) return;
        CommandCommunicationBase.LineAdmission = CommandLineHoldRefusal;
        Radio.CommandNotSent += (radio, command, why) =>
            Tracing.TraceLine("CommandLine: not sent - '" + command.Trim() + "': " + why, TraceLevel.Warning);
    }

    /// <summary>For tests: put the app's admission back after a test replaced it.</summary>
    internal static void ReinstallCommandLineHoldForTests() => CommandCommunicationBase.LineAdmission = CommandLineHoldRefusal;

    /// <summary>The claims that may hold, published by CheckPowerClaim at every add and remove under its list lock.</summary>
    internal static void PublishCommandLineClaims(CheckPowerClaim[] live) => Volatile.Write(ref s_lineClaims, live);

    /// <summary>
    /// The check keys that may hold, published at every change of
    /// <see cref="s_keysThatMayHold"/>. The copy and its publication are one step
    /// under <see cref="s_lineKeysSync"/>, so the last one published is the
    /// newest copy.
    /// </summary>
    private static void PublishCommandLineKeys()
    {
        lock (s_lineKeysSync) Volatile.Write(ref s_lineKeys, s_keysThatMayHold.ToArray());
    }

    /// <summary>
    /// The line's admission (MIGRATION.md item 35): null to write it, else why
    /// not. Asked under the adapter's write gate. The fast path, with no claim
    /// and no check key that may hold, reads two references and returns.
    /// </summary>
    internal static string? CommandLineHoldRefusal(in CommandLine line) =>
        CommandLineHoldRefusalFrom(Volatile.Read(ref s_lineClaims), Volatile.Read(ref s_lineKeys), in line);

    /// <summary>
    /// <see cref="CommandLineHoldRefusal"/> on the snapshots given: the fast path
    /// is the length test. Separate so a test can measure it on empty snapshots
    /// while other tests hold claims of their own.
    /// </summary>
    internal static string? CommandLineHoldRefusalFrom(CheckPowerClaim[] claims, KeyValuePair<OwnKey, CheckPowerClaim>[] keys, in CommandLine line)
    {
        if (claims.Length == 0 && keys.Length == 0) return null;
        return CommandLineHeldRefusal(in line, claims, keys);
    }

    /// <summary>
    /// The slow path: something may hold. Every OFF goes (urgent, an unkey of
    /// ours, a stop); on the line's own connection, a carrier start goes only
    /// with its holder's authority; every other line is read by the hold's one
    /// rule body against each holder's published rules.
    /// </summary>
    private static string? CommandLineHeldRefusal(in CommandLine line, CheckPowerClaim[] claims, KeyValuePair<OwnKey, CheckPowerClaim>[] keys)
    {
        var connection = line.Connection;
        if (connection == null) return null;
        string raw;
        try { raw = line.Command; }
        catch { return null; }
        // A line carrying more than one command is judged before any exemption
        // (repair round fifteen, Codex's eighteenth recheck, blocking 3): a
        // stop, an urgent write or an unkey never authorises another command
        // written with it.
        bool compound = CommandGrammar.IsCompound(raw.AsSpan());
        // An OFF is never stopped (the first guarantee): a forced write, an
        // unkey of our own carrier, and nothing asked at all for them.
        if (!compound && (line.Urgent || line.Unkey)) return null;
        try
        {
            CheckPowerClaim? one = null;
            List<CheckPowerClaim>? more = null;
            foreach (var claim in claims)
                if (claim != null && claim.IsOpen && ReferenceEquals(claim.Connection, connection)) Holder(claim, ref one, ref more);
            foreach (var pair in keys)
                if (pair.Key != null && pair.Value != null && CheckKeyHolds(pair.Key, pair.Value, connection, record: false))
                    Holder(pair.Value, ref one, ref more);
            if (one == null) return null;

            // The one grammar (repair round fifteen): the same reading decides
            // stop and start, so they can never disagree about a line.
            var carrier = CommandGrammar.Of(raw);
            // Two commands in one line would be judged as one (the radio splits
            // on the line ending, FlexLib never sends one): while held it goes
            // only when every command it carries is a stop.
            if (compound)
                return carrier == CarrierCommand.Stop ? null
                    : "a command line carrying more than one command, while an Audio Check holds the transmitter";
            if (carrier == CarrierCommand.Stop) return null;
            string command = Collapse(raw);
            bool start = carrier == CarrierCommand.Start;
            var change = start ? null : CheckPowerClaim.PowerRoute.Classify(command);
            string? why = Judge(one, in line, command, start, change, connection);
            if (why != null || more == null) return why;
            foreach (var claim in more)
                if (Judge(claim, in line, command, start, change, connection) is { } refused) return refused;
            return null;
        }
        catch (Exception ex)
        {
            // Fail closed only where that is safe (the sixth guarantee): a stop
            // still goes, by the same grammar and the same compound rule as
            // FlexLib's own catch (CommandLine.GoesWhateverTheAnswer); anything
            // else is refused while something may hold.
            bool stop;
            try { stop = CommandGrammar.Of(raw) == CarrierCommand.Stop; }
            catch { stop = false; }
            return stop ? null : "the hold could not read this command (" + ex.GetType().Name + ")";
        }

        static void Holder(CheckPowerClaim claim, ref CheckPowerClaim? one, ref List<CheckPowerClaim>? more)
        {
            if (one == null) { one = claim; return; }
            if (ReferenceEquals(one, claim)) return;
            more ??= new List<CheckPowerClaim>(2);
            if (!more.Contains(claim)) more.Add(claim);
        }
    }

    /// <summary>One holder's answer to a line (see <see cref="CommandLineHeldRefusal"/>).</summary>
    private static string? Judge(CheckPowerClaim claim, in CommandLine line, string command, bool start,
        CheckPowerClaim.PowerRoute.Change? change, CommandConnection connection)
    {
        // The holder's own write, carried here with its authority, is its own
        // business (a key of its own, or a power it set while collecting).
        if (ReferenceEquals(RecordedLine.Granted(line.Authority), claim)) return null;
        if (start)
            return "a transmitter start ('" + command + "') while the Audio Check's claim " + claim.Name + " holds the transmitter";
        var asked = change ?? claim.TransmitSliceTuneAtTheBytes(command, connection);
        return asked is { } c ? claim.RefusalAtTheBytes(c, line.SenderThread, connection, RecordedLine.OwnDrive(line.Authority, command)) : null;
    }

    /// <summary>
    /// What a recorded send hands its own line (#1444, repair round sixteen,
    /// Codex's nineteenth recheck), as <see cref="CommandWriteAuthority"/>: the
    /// token of the drive it recorded before the bytes, so the question at the
    /// bytes judges the line without its own record, and the authority that
    /// was already granted on the thread, which it carries unchanged.
    /// </summary>
    /// <remarks>
    /// A send nested on the same thread while this is granted (in a pin's
    /// callback) inherits it. The token is used only for a line whose command
    /// is this one's, so a nested drive of another value or transverter never
    /// has another line's record left out of its bound. A nested identical line
    /// has the same value as the record it leaves out, so leaving it out can
    /// only refuse more (with no other evidence) and never less.
    /// </remarks>
    internal sealed class RecordedLine
    {
        internal RecordedLine(object? outer, string command, long driveToken)
        {
            Outer = outer;
            Command = Collapse(command ?? "");
            DriveToken = driveToken;
        }

        /// <summary>The authority granted on the thread before this one; null for none.</summary>
        internal object? Outer { get; }
        /// <summary>The recorded command, spaces collapsed as the admission collapses a line.</summary>
        internal string Command { get; }
        /// <summary>The drive evidence's token for this command (<see cref="TransverterDriveEvidence.Writing"/>).</summary>
        internal long DriveToken { get; }

        /// <summary>The authority a line really carries, with every recorded send's wrapper taken off.</summary>
        internal static object? Granted(object? authority)
        {
            while (authority is RecordedLine r) authority = r.Outer;
            return authority;
        }

        /// <summary>The drive token of the recorded send whose command <paramref name="command"/> (collapsed) is; 0 when none.</summary>
        internal static long OwnDrive(object? authority, string command)
        {
            for (var a = authority; a is RecordedLine r; a = r.Outer)
                if (string.Equals(r.Command, command, StringComparison.OrdinalIgnoreCase)) return r.DriveToken;
            return 0;
        }
    }

    /// <summary>
    /// A command that starts a carrier of ours, or a carrier command that
    /// cannot be read (repair rounds fourteen and fifteen): FlexLib's one
    /// grammar (<see cref="CommandGrammar.Of"/>), the same reading the stop
    /// exemption makes, so the two can never disagree about a line. A key
    /// (<c>xmit 1</c>), a tune carrier or a tuner (<see cref="IsRawTuneStart"/>),
    /// CW sent as text (<c>cwx send</c>, <c>cwx macro send</c>, <c>cwx insert</c>),
    /// and the CW key or PTT closed by command (<c>cw key 1</c>,
    /// <c>cw key immediate 1</c>, <c>cw ptt 1</c>). CW keyed over the network
    /// stream is not a command line, and is not seen.
    /// </summary>
    internal static bool IsCarrierStart(string? command) => CommandGrammar.Of(command) == CarrierCommand.Start;

    /// <summary>Runs of spaces and tabs as one space, trimmed; case kept (an antenna's name keeps its case).</summary>
    internal static string Collapse(string command)
    {
        var parts = command.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }
}
