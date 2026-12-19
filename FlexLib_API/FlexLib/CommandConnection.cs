#nullable enable
using System;

namespace Flex.Smoothlake.FlexLib;

// JJFlex patch: producer identity contract. Reapply with MIGRATION.md item 14.
/// <summary>One command transport attempt. Reference identity survives delayed callbacks.</summary>
public sealed class CommandConnection
{
    internal CommandConnection() { }
    public Guid Id { get; } = Guid.NewGuid();
    internal bool WasConnected { get; set; }
    public CommandConnectionState State { get; internal set; } = CommandConnectionState.Connecting;
}

public enum CommandConnectionState { Connecting, Connected, Disconnected }

public sealed class CommandConnectionChanged
{
    internal CommandConnectionChanged(CommandConnection connection, CommandConnectionState state)
    { Connection = connection; State = state; WasConnected = connection.WasConnected; }
    public CommandConnection Connection { get; }
    public CommandConnectionState State { get; }
    public bool WasConnected { get; }
}

public sealed class CommandDataReceived
{
    internal CommandDataReceived(CommandConnection connection, string text)
    { Connection = connection; Text = text; }
    public CommandConnection Connection { get; }
    public string Text { get; }
}

public enum RadioClientReportKind { Handle, Connected, Disconnected }

/// <summary>Immutable command-reader evidence, independent of discovery collection membership.</summary>
public sealed class RadioClientReport
{
    internal RadioClientReport(CommandConnection connection, RadioClientReportKind kind,
        uint handle, string? clientId = null, string? program = null, string? station = null,
        bool localPtt = false)
    {
        Connection = connection; Kind = kind; Handle = handle; ClientId = clientId;
        Program = program; Station = station; LocalPtt = localPtt;
    }
    public CommandConnection Connection { get; }
    public RadioClientReportKind Kind { get; }
    public uint Handle { get; }
    public string? ClientId { get; }
    public string? Program { get; }
    public string? Station { get; }
    public bool LocalPtt { get; }
}

// JJFlex patch: write-time gate (MIGRATION.md item 21). A caller pins its command
// writes, on this thread, to the CommandConnection it checked, with an optional
// predicate. The transport admits a pinned write only to that connection, still
// Connected, and only if the predicate still holds when the write really happens,
// asked under ConnectionSync so a report the reader has dispatched is seen. Nothing
// is held across I/O: the decision is made under the gate, the bytes go out after.
// A refused write is not written; the pin records why and calls the caller back.
// Unpinned writes (the emergency kill, every ordinary command) are untouched.
public sealed class CommandWritePin : IDisposable
{
    [ThreadStatic] private static CommandWritePin? _current;
    private readonly CommandWritePin? _outer;
    private bool _disposed;

    /// <summary>How long a predicate waits for the dispatch gate before the write fails closed.</summary>
    public static TimeSpan SerializeBound { get; set; } = TimeSpan.FromMilliseconds(100);

    private CommandWritePin(CommandConnection connection, Func<string?>? predicate, Action<string>? onRefused, bool sendWhenUnconfirmed,
        Func<string?>? atTheBytes)
    {
        Connection = connection;
        Predicate = predicate;
        OnRefused = onRefused;
        SendWhenUnconfirmed = sendWhenUnconfirmed;
        AtTheBytes = atTheBytes;
        _outer = _current;
        _current = this;
    }

    /// <summary>Pin this thread's command writes, until Dispose, to <paramref name="connection"/>.</summary>
    /// <param name="predicate">Asked at each write, under the transport's dispatch gate: null to write, else why not. It must only read state: no I/O, no locks.</param>
    /// <param name="onRefused">Told why, on the writing thread, when a write is refused.</param>
    /// <param name="sendWhenUnconfirmed">For an UNKEY of the caller's own carrier: when the
    /// dispatch gate cannot be had in time, or the predicate throws, the write still goes,
    /// after the predicate is asked without the gate. Only the predicate's positive answer,
    /// or a connection that is not the pinned one, refuses it. Never refused by contention.</param>
    /// <param name="atTheBytes">JJFlex patch: write order (MIGRATION.md item 25). Asked
    /// under the adapter's write gate, after admission and immediately before the
    /// writer, with no other lock: null to write, else why not. For a restore's
    /// "has the operator chosen since" question, whose answer a local write by the
    /// command loop can change. It must only read memory: no I/O, no locks.</param>
    public static CommandWritePin Pin(CommandConnection connection, Func<string?>? predicate = null, Action<string>? onRefused = null,
        bool sendWhenUnconfirmed = false, Func<string?>? atTheBytes = null) =>
        new CommandWritePin(connection ?? throw new ArgumentNullException(nameof(connection)), predicate, onRefused, sendWhenUnconfirmed,
            atTheBytes);

    internal static CommandWritePin? Current => _current;
    public CommandConnection Connection { get; }
    public Func<string?>? Predicate { get; }
    private Action<string>? OnRefused { get; }

    /// <summary>An unkey: contention or an unanswerable predicate never refuses it.</summary>
    public bool SendWhenUnconfirmed { get; }

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). The question asked at the bytes, under the write gate; null for none.</summary>
    public Func<string?>? AtTheBytes { get; }

    // JJFlex patch: write order (MIGRATION.md item 25), rulings round two (Codex's R2).
    [ThreadStatic] private static int _urgentDepth;

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). This thread's writes are urgent: a forced OFF.</summary>
    internal static bool UrgentNow => _urgentDepth > 0;

    /// <summary>
    /// JJFlex patch: write order (MIGRATION.md item 25). Mark this thread's
    /// command writes, until Dispose, as urgent: at the adapter's write gate they
    /// go before every ordinary waiter. Only for a forced OFF.
    /// </summary>
    public static IDisposable UrgentWrites() => new UrgentScope();

    private sealed class UrgentScope : IDisposable
    {
        private bool _disposed;
        public UrgentScope() => _urgentDepth++;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _urgentDepth--;
        }
    }

    // JJFlex patch: write order (MIGRATION.md item 25), reports held at the bytes
    // (#1452 repair round 9). For ONE app caller, a stranded tune key's automatic
    // unkey: its decision and its bytes must be one moment for the radio's
    // reports, so a pinned write in this scope holds the transport's dispatch gate
    // (ConnectionSync) from its admission question, through its question at the
    // bytes, to its writer's return, and NEVER while it waits for an earlier
    // writer. The order, in the adapter's Write:
    //   1. AdmitWrite takes the dispatch gate, bounded by SerializeBound, asks the
    //      pin's predicate and, admitted, keeps it.
    //   2. EnterWriteGate: the write gate free, it is taken at once and both are
    //      held. Busy, the dispatch gate is let go FIRST, the write gate waited
    //      for with no dispatch gate held, and then the dispatch gate only TRIED,
    //      with no wait.
    //   3. AdmitAtTheBytes asks the pin's question at the bytes under both; the
    //      writer runs under both; ExitWriteGate lets both go.
    // Never a wait for the dispatch gate while the write gate is held, so no
    // reader can be frozen behind an earlier writer. A dispatch gate not had,
    // at the admission within the bound or at the bytes at once, refuses the
    // write (fails closed, never the unkey's contention fallback) and is noted as
    // contention, so the caller can ask again. Every other write is unchanged.
    [ThreadStatic] private static ReportsHold? _reportsHold;

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). The scope holding reports at the bytes on this thread, or null.</summary>
    internal static ReportsHold? ReportsHoldNow => _reportsHold;

    /// <summary>
    /// JJFlex patch: write order (MIGRATION.md item 25), #1452 repair round 9.
    /// Until Dispose, this thread's pinned writes hold the transport's dispatch
    /// gate from their admission question to their writer's return, and never
    /// while waiting for the write gate (see the order above). A write whose
    /// reports cannot be held still is refused and noted as contention. Only for
    /// a decision that must agree with the radio's last line at its bytes.
    /// </summary>
    public static ReportsHold HoldReportsAtTheBytes() => new ReportsHold();

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). See <see cref="HoldReportsAtTheBytes"/>. One thread's scope; its outcome for the caller's trace.</summary>
    public sealed class ReportsHold : IDisposable
    {
        private readonly ReportsHold? _outer;
        private bool _disposed;
        private object? _held;

        internal ReportsHold()
        {
            _outer = _reportsHold;
            _reportsHold = this;
        }

        /// <summary>Why a write in this scope was refused because a report was being dispatched, or null: the caller may ask again.</summary>
        public string? Contention { get; private set; }

        /// <summary>A write in this scope waited for the adapter's write gate, holding no dispatch gate, for <see cref="WriteGateWait"/>.</summary>
        public bool WaitedForTheWriteGate { get; private set; }

        /// <summary>How long a write in this scope waited for the adapter's write gate.</summary>
        public TimeSpan WriteGateWait { get; private set; }

        /// <summary>A write in this scope reached its bytes holding the dispatch gate.</summary>
        public bool HeldAtTheBytes { get; private set; }

        internal bool Holds(object sync) => ReferenceEquals(_held, sync);

        internal bool Holding => _held != null;

        /// <summary>Keep <paramref name="sync"/>, entered once more by this thread: held once, however often entered.</summary>
        internal void Hold(object sync)
        {
            if (_held != null) System.Threading.Monitor.Exit(sync);
            else _held = sync;
        }

        /// <summary>Let the dispatch gate this scope holds go.</summary>
        internal void Release()
        {
            var held = _held;
            _held = null;
            if (held != null) System.Threading.Monitor.Exit(held);
        }

        internal void NoteContention(string why) => Contention ??= why;

        internal void NoteWaited(TimeSpan waited)
        {
            WaitedForTheWriteGate = true;
            WriteGateWait = waited;
        }

        internal void NoteHeldAtTheBytes() => HeldAtTheBytes = true;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // A safety net: an adapter that left before its write gate never let it go.
            Release();
            _reportsHold = _outer;
        }
    }

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). Why this write may not reach its bytes, set at the write gate for a write whose reports are held; null otherwise.</summary>
    internal string? HeldRefusal { get; set; }

    /// <summary>The first refusal of a write under this pin, or null.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Writes admitted under this pin (the gate said yes; nothing is yet known about the bytes).</summary>
    public int Admitted { get; private set; }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 22): writes whose writer RETURNED without an
    /// exception, the bytes handed to the stream. Never counted at admission: a
    /// writer that is missing or throws refuses the pin instead (Codex's #596 B15).
    /// </summary>
    public int Written { get; private set; }

    internal void Refuse(string why)
    {
        Refusal ??= why;
        try { OnRefused?.Invoke(why); } catch { }
    }

    internal void Admit() => Admitted++;

    internal void Delivered(bool ok, string? why)
    {
        if (ok)
        {
            Written++;
            try { OnWritten?.Invoke(); } catch { }
        }
        else Refuse(why ?? "the write failed");
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 22): called on the writing thread at the
    /// moment a pinned write's writer has returned without an exception, before
    /// the caller resumes (round 10, Codex's #863 F2). The app records what the
    /// radio had reported by then, so a report parsed after this point counts as
    /// after the write. It must only read state: no I/O, no locks.
    /// </summary>
    public Action? OnWritten { get; set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _current = _outer;
    }
}

// JJFlex patch: write order (MIGRATION.md item 25). One writer at a time per
// adapter; an urgent write (a forced OFF) goes before every ordinary waiter
// (rulings round two, Codex's R2). Monitor-based, so it costs nothing when free.
public sealed class CommandWriteGate
{
    private readonly object _sync = new object();
    private bool _held;
    private int _urgentWaiting;

    internal CommandWriteGate() { }

    /// <summary>Take the gate: an urgent writer waits only for the holder; an ordinary one also for every urgent waiter.</summary>
    public void Enter(bool urgent)
    {
        lock (_sync)
        {
            if (urgent) _urgentWaiting++;
            WaitRegisteredLocked(urgent);
        }
    }

    /// <summary>
    /// Take the gate without blocking the caller (rulings round three, Codex's
    /// F2). An urgent writer is REGISTERED here, synchronously, before any wait
    /// is handed to the thread pool, so no ordinary writer can enter ahead of it
    /// while the pool is busy. Completed at once when the gate is free.
    /// </summary>
    public System.Threading.Tasks.Task EnterAsync(bool urgent)
    {
        lock (_sync)
        {
            if (!_held && (urgent || _urgentWaiting == 0))
            {
                _held = true;
                return System.Threading.Tasks.Task.CompletedTask;
            }
            if (urgent) _urgentWaiting++;
        }
        return System.Threading.Tasks.Task.Run(() =>
        {
            lock (_sync) WaitRegisteredLocked(urgent);
        });
    }

    /// <summary>Urgent writers waiting now, registered. For tests and traces.</summary>
    public int UrgentWaiting { get { lock (_sync) return _urgentWaiting; } }

    /// <summary>Wait for the gate, this writer already registered if urgent; then hold it. Call holding _sync.</summary>
    private void WaitRegisteredLocked(bool urgent)
    {
        try
        {
            while (_held || (!urgent && _urgentWaiting > 0))
                System.Threading.Monitor.Wait(_sync);
        }
        finally
        {
            if (urgent) _urgentWaiting--;
        }
        _held = true;
    }

    /// <summary>Take the gate only if it can be had at once.</summary>
    public bool TryEnter(bool urgent = false)
    {
        lock (_sync)
        {
            if (_held || (!urgent && _urgentWaiting > 0)) return false;
            _held = true;
            return true;
        }
    }

    /// <summary>Let it go; every waiter re-checks, an urgent one first by the rule above.</summary>
    public void Exit()
    {
        lock (_sync)
        {
            _held = false;
            System.Threading.Monitor.PulseAll(_sync);
        }
    }
}

// JJFlex patch: one admission for every command line (MIGRATION.md item 35).
// Ruled by Noel 2026-12-18 (S4, Route A): "yes A, and it wouldn't be the only
// time we've fixed flexlib." Every command FlexLib writes through an adapter's
// Write or WriteAsync, raw or from a typed setter, is asked ONE question under
// the adapter's write gate, immediately before its writer: the line itself,
// decoded from its framing, with the attempt it is written through. The app
// supplies the decision (CommandCommunicationBase.LineAdmission); FlexLib knows
// nothing of what it decides. A refused line is not written, and its sender is
// told (CommandCommunicationBase.TakeLineOutcome, Radio.SendCommand).
/// <summary>
/// JJFlex patch (MIGRATION.md item 35). One command line as an adapter is about
/// to write it: the line, decoded from its framing (<c>C</c> or <c>CD</c>, the
/// decimal sequence, <c>|</c>, the command), and the connection of the attempt it
/// is written through. Decoding allocates nothing; <see cref="Command"/> does.
/// </summary>
public readonly struct CommandLine
{
    private readonly int _start, _length;

    internal CommandLine(CommandConnection? connection, string text, object? authority, bool urgent, bool unkey, int senderThread)
        : this(connection, text, authority, urgent, unkey, senderThread, null) { }

    internal CommandLine(CommandConnection? connection, string text, object? authority, bool urgent, bool unkey, int senderThread,
        CommandLineTicket? ticket)
    {
        Ticket = ticket;
        Connection = connection;
        SenderThread = senderThread;
        Text = text ?? "";
        Authority = authority;
        Urgent = urgent;
        Unkey = unkey;
        int end = Text.Length;
        while (end > 0 && (Text[end - 1] == '\n' || Text[end - 1] == '\r')) end--;
        Framed = false;
        Verbose = false;
        Sequence = 0;
        _start = 0;
        _length = end;
        // The one decoder (repair round fifteen): the same one reads every
        // command a compound line carries (CommandGrammar).
        int framing = FramingLength(Text.AsSpan(0, end), out bool verbose, out int seq);
        if (framing == 0) return;
        Framed = true;
        Verbose = verbose;
        Sequence = seq;
        _start = framing;
        _length = end - _start;
    }

    /// <summary>The connection of the attempt or session the line is written through; null when there is none.</summary>
    public CommandConnection? Connection { get; }

    /// <summary>The line exactly as the adapter was given it.</summary>
    public string Text { get; }

    /// <summary>True when the line carries FlexLib's command framing; false for anything else, whose command is the whole line.</summary>
    public bool Framed { get; }

    /// <summary>The framing was <c>CD</c> (FlexLib's verbose replies).</summary>
    public bool Verbose { get; }

    /// <summary>The framing's sequence number; 0 when not framed.</summary>
    public int Sequence { get; }

    /// <summary>The command, without its framing or line ending (allocates).</summary>
    public string Command => Text.Substring(_start, _length);

    /// <summary>The command, without its framing or line ending, without allocating.</summary>
    public ReadOnlySpan<char> CommandSpan => Text.AsSpan(_start, _length);

    /// <summary>
    /// What the calling thread authorized when the write began
    /// (<see cref="CommandWriteAuthority.Grant"/>), captured before any await; null for none.
    /// </summary>
    public object? Authority { get; }

    /// <summary>The write is urgent (a forced OFF, <see cref="CommandWritePin.UrgentWrites"/>).</summary>
    public bool Urgent { get; }

    /// <summary>The write's pin is an unkey of the caller's own carrier (<see cref="CommandWritePin.SendWhenUnconfirmed"/>).</summary>
    public bool Unkey { get; }

    /// <summary>The managed thread that called the adapter's Write, read before any await.</summary>
    public int SenderThread { get; }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round fifteen): where this
    /// write's outcome is told, bound when the write began; null for a line
    /// built outside an adapter.
    /// </summary>
    internal CommandLineTicket? Ticket { get; }

    /// <summary>
    /// True when every command the line carries ends or lowers nothing but a
    /// carrier of the radio's own (<see cref="CommandGrammar"/>, the one grammar
    /// the app's start decision reads too). An admission that cannot answer
    /// never stops one of these. Allocates; asked only off the fast path.
    /// </summary>
    public bool IsStop => StopCommand(Command);

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round fifteen): the line
    /// carries more than one command (a line break inside it, after its own
    /// ending is taken off). Judged as a whole, before any stop exemption.
    /// </summary>
    public bool IsCompound => CommandGrammar.IsCompound(CommandSpan);

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round fifteen): what goes
    /// whatever an admission answers, or when it throws. A single command that
    /// is urgent, an unkey of the caller's own carrier, or a stop; a compound
    /// line only when every command in it is a stop, urgent or not, because a
    /// stop never authorises another command written with it.
    /// </summary>
    public bool GoesWhateverTheAnswer => IsCompound ? IsStop : (Urgent || Unkey || IsStop);

    /// <summary>See <see cref="IsStop"/>: whether <paramref name="command"/>, without framing, is a stop (<see cref="CommandGrammar.Of"/>).</summary>
    public static bool StopCommand(string? command) => CommandGrammar.Of(command) == CarrierCommand.Stop;

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round fifteen): the length of
    /// FlexLib's framing (<c>C</c> or <c>CD</c>, the decimal sequence, <c>|</c>)
    /// at the start of <paramref name="text"/>, or 0
    /// when it carries none. The one decoder, for the line and for every command
    /// a compound line carries.
    /// </summary>
    internal static int FramingLength(ReadOnlySpan<char> text, out bool verbose, out int sequence)
    {
        verbose = false;
        sequence = 0;
        int end = text.Length;
        if (end < 3 || text[0] != 'C') return 0;
        int i = 1;
        bool cd = text[1] == 'D';
        if (cd) i = 2;
        int digits = i;
        long seq = 0;
        while (i < end && text[i] >= '0' && text[i] <= '9' && i - digits < 10)
        {
            seq = seq * 10 + (text[i] - '0');
            i++;
        }
        if (i == digits || i >= end || text[i] != '|' || seq > int.MaxValue) return 0;
        verbose = cd;
        sequence = (int)seq;
        return i + 1;
    }
}

/// <summary>JJFlex patch (MIGRATION.md item 35, repair round fifteen): what a command does to a carrier of the radio's own.</summary>
public enum CarrierCommand
{
    /// <summary>Neither starts nor stops a carrier; read by the hold's rules for what else it changes.</summary>
    Other,
    /// <summary>Ends or lowers nothing but a carrier: never stopped.</summary>
    Stop,
    /// <summary>Starts a carrier, or is a carrier command that cannot be read: held while a check holds.</summary>
    Start,
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35, repair round fifteen). The ONE grammar
/// for whether a command starts or stops a carrier of the radio's own, read by
/// the stop exemption (<see cref="CommandLine.StopCommand"/>), the app's start
/// decision and the catch path when a decision throws, so stop and start can
/// never disagree about a line. Until round fifteen they were two vocabularies
/// and the vendor's own <c>cw key immediate 0</c> was read as a start by both
/// (Codex's eighteenth recheck, blocking 1).
/// </summary>
/// <remarks>
/// <para>Every carrier command FlexLib builds (MIGRATION.md item 35 lists each with its method):</para>
/// <list type="bullet">
/// <item><c>xmit V</c>: a stop when V is 0, off or false; otherwise a start (an
/// unreadable value included).</item>
/// <item><c>transmit tune V</c> and <c>transmit tune=V</c>: the same.</item>
/// <item><c>transmit set inhibit=1</c> and <c>transmit bandset N inhibit=1</c>,
/// alone on their line: stops.</item>
/// <item><c>atu start</c> a start; <c>atu bypass</c> a stop; <c>atu clear</c>
/// and <c>atu set</c> other; any other <c>atu</c> verb a start.</item>
/// <item><c>cw key V ...</c>, <c>cw ptt V ...</c> and <c>cw key immediate V</c>:
/// V decides, as for <c>xmit</c>. Other <c>cw</c> verbs are settings.</item>
/// <item><c>cwx send</c>, <c>cwx insert</c> and <c>cwx macro send</c> starts;
/// <c>cwx clear</c> and <c>cwx erase</c> stops; <c>cwx delay</c>,
/// <c>cwx wpm</c>, <c>cwx qsk_enabled</c> and <c>cwx macro save</c> other; any
/// other <c>cwx</c> verb a start.</item>
/// <item><c>tgxl autotune</c> a start (the tuner asks the radio for a tune
/// carrier); other <c>tgxl</c> verbs are settings.</item>
/// </list>
/// <para>A compound line (more than one command) is a stop only when every
/// command in it is a stop, a start when any is, and other otherwise; each
/// command's own framing is read by the same decoder as the line's.</para>
/// </remarks>
public static class CommandGrammar
{
    private static readonly char[] s_breaks = { '\r', '\n' };
    private static readonly char[] s_blanks = { ' ', '\t' };

    /// <summary>The command carries a line break: more than one command.</summary>
    public static bool IsCompound(ReadOnlySpan<char> command) => command.IndexOfAny('\r', '\n') >= 0;

    /// <summary>What <paramref name="command"/>, without its own framing, does to a carrier.</summary>
    public static CarrierCommand Of(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return CarrierCommand.Other;
        if (command.IndexOfAny(s_breaks) < 0) return OfOne(command);
        bool any = false, stops = true, start = false;
        foreach (string part in command.Split(s_breaks))
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
            any = true;
            string trimmed = part.TrimStart();
            int framing = CommandLine.FramingLength(trimmed.AsSpan(), out _, out _);
            var kind = OfOne(trimmed.Substring(framing));
            if (kind == CarrierCommand.Start) start = true;
            if (kind != CarrierCommand.Stop) stops = false;
        }
        return start ? CarrierCommand.Start : any && stops ? CarrierCommand.Stop : CarrierCommand.Other;
    }

    private static CarrierCommand OfOne(string command)
    {
        string[] t = command.Trim().ToLowerInvariant().Split(s_blanks, StringSplitOptions.RemoveEmptyEntries);
        if (t.Length == 0) return CarrierCommand.Other;
        switch (t[0])
        {
            case "xmit":
                return Keyed(t.Length >= 2 ? t[1] : null);
            case "transmit":
                if (t.Length < 2) return CarrierCommand.Other;
                if (t[1] == "tune") return Keyed(t.Length >= 3 ? t[2] : null);
                if (t[1].StartsWith("tune=", StringComparison.Ordinal)) return Keyed(t[1].Substring("tune=".Length));
                if (t[1] == "set" && t.Length == 3 && t[2] == "inhibit=1") return CarrierCommand.Stop;
                if (t[1] == "bandset" && t.Length == 4 && t[3] == "inhibit=1") return CarrierCommand.Stop;
                return CarrierCommand.Other;
            case "atu":
                if (t.Length < 2) return CarrierCommand.Start;
                return t[1] switch
                {
                    "bypass" => CarrierCommand.Stop,
                    "clear" or "set" => CarrierCommand.Other,
                    _ => CarrierCommand.Start,
                };
            case "cw":
                if (t.Length < 2 || !(t[1] is "key" or "ptt")) return CarrierCommand.Other;
                int at = t.Length >= 3 && t[1] == "key" && t[2] == "immediate" ? 3 : 2;
                return Keyed(t.Length > at ? t[at] : null);
            case "cwx":
                if (t.Length < 2) return CarrierCommand.Start;
                switch (t[1])
                {
                    case "clear":
                    case "erase":
                        return CarrierCommand.Stop;
                    case "delay":
                    case "wpm":
                    case "qsk_enabled":
                        return CarrierCommand.Other;
                    case "macro":
                        return t.Length >= 3 && t[2] == "save" ? CarrierCommand.Other : CarrierCommand.Start;
                    default:
                        return CarrierCommand.Start;
                }
            case "tgxl":
                return t.Length >= 2 && t[1] == "autotune" ? CarrierCommand.Start : CarrierCommand.Other;
            default:
                return CarrierCommand.Other;
        }

        static CarrierCommand Keyed(string? value) => value is "0" or "off" or "false" ? CarrierCommand.Stop : CarrierCommand.Start;
    }
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35). The app's question of a command line,
/// asked under the adapter's write gate: null to write it, else why not. It must
/// read only immutable, safely published memory: no lock, no I/O, no callback.
/// </summary>
public delegate string? CommandLineAdmission(in CommandLine line);

/// <summary>
/// JJFlex patch (MIGRATION.md item 35). What a line written now is, by the
/// adapter's own account, once its write has returned.
/// </summary>
public enum CommandLineOutcome
{
    /// <summary>No adapter said (an adapter that reports nothing): read as written, as before this patch.</summary>
    None,
    /// <summary>The writer returned without an exception: the bytes were handed to the stream.</summary>
    Written,
    /// <summary>Refused before any byte (a pin, the line's admission, no writer): it never reached the radio.</summary>
    NotWritten,
    /// <summary>The writer was called and failed: some bytes may have reached the radio.</summary>
    Failed,
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35, repair round fifteen). One synchronous
/// sender's outcome: opened by <see cref="CommandCommunicationBase.BeginLineOutcome"/>
/// and closed by <see cref="CommandCommunicationBase.TakeLineOutcome(CommandLineOutcomeScope, out string?)"/>.
/// Only the first line BEGUN on this thread while it is the innermost scope is
/// its line, so a send nested in that line's callbacks (a refusal, a write
/// reported) has a scope of its own or none, and can neither take nor
/// overwrite this one's outcome.
/// </summary>
public sealed class CommandLineOutcomeScope : IDisposable
{
    internal readonly CommandLineOutcomeScope? Outer;
    internal CommandLineTicket? Owner;
    private CommandLineOutcome _outcome;
    private string? _why;
    internal bool Closed;

    internal CommandLineOutcomeScope(CommandLineOutcomeScope? outer) { Outer = outer; }

    internal void Tell(CommandLineOutcome outcome, string? why)
    {
        lock (this) { if (_outcome == CommandLineOutcome.None) { _outcome = outcome; _why = why; } }
    }

    /// <summary>This scope's line's outcome so far, and why when it was not written or failed.</summary>
    public CommandLineOutcome Outcome(out string? why)
    {
        lock (this) { why = _why; return _outcome; }
    }

    /// <summary>Close the scope (and any left open inside it) without reading it.</summary>
    public void Dispose() => CommandCommunicationBase.CloseScope(this);
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35, repair round fifteen). The outcome of the
/// first command line this thread BEGINS after the watch opens
/// (<see cref="CommandCommunicationBase.WatchFirstLine"/>): for a caller of a
/// FlexLib setter, which sends one line and then raises its notifications, whose
/// handlers may send more. Each watch is its own: one opened inside those
/// handlers cannot reset or take another's. Dispose when done.
/// </summary>
public sealed class FirstLineWatch : IDisposable
{
    private CommandLineOutcome _outcome;
    private string? _why;
    internal bool Claimed;

    internal void Tell(CommandLineOutcome outcome, string? why)
    {
        lock (this) { if (_outcome == CommandLineOutcome.None) { _outcome = outcome; _why = why; } }
    }

    /// <summary>
    /// The first line's outcome, and why when it was not written or failed;
    /// None when no line was begun, or its adapter has not reported (an
    /// asynchronous write still in flight, or an adapter that reports nothing).
    /// </summary>
    public CommandLineOutcome Outcome(out string? why)
    {
        lock (this) { why = _why; return _outcome; }
    }

    /// <summary>Stop watching (a watch that already has its line keeps it).</summary>
    public void Dispose() => CommandCommunicationBase.CloseWatch(this);
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35, repair round fifteen). Where one write
/// invocation's outcome is told: the sender's scope it was the first line of,
/// if any, and the watches it was the first line of. Bound when the write
/// began, on the calling thread, before any await, and carried in its
/// <see cref="CommandLine"/>, so an outcome reported on another thread (an
/// asynchronous write) still reaches only its own sender.
/// </summary>
public sealed class CommandLineTicket
{
    private readonly CommandLineOutcomeScope? _scope;
    private readonly FirstLineWatch[]? _watches;
    private int _told;

    internal CommandLineTicket(CommandLineOutcomeScope? scope, FirstLineWatch[]? watches)
    {
        _scope = scope;
        _watches = watches;
    }

    /// <summary>Tell this write's outcome to its own sender and watches; the first word stands.</summary>
    internal void Tell(CommandLineOutcome outcome, string? why)
    {
        if (System.Threading.Interlocked.Exchange(ref _told, 1) != 0) return;
        _scope?.Tell(outcome, why);
        if (_watches != null) foreach (var w in _watches) w.Tell(outcome, why);
    }
}

/// <summary>
/// JJFlex patch (MIGRATION.md item 35). A token the calling thread hands every
/// command line it writes until Dispose (<see cref="CommandLine.Authority"/>):
/// how the app's admission knows a line is the very write it permits. Captured
/// by the adapter on the calling thread, before any await. Nests.
/// </summary>
public static class CommandWriteAuthority
{
    [ThreadStatic] private static object? _current;

    /// <summary>This thread's authority now, or null.</summary>
    public static object? Current => _current;

    /// <summary>Hand <paramref name="token"/> to this thread's command writes until Dispose.</summary>
    public static IDisposable Grant(object token) => new Scope(token ?? throw new ArgumentNullException(nameof(token)));

    private sealed class Scope : IDisposable
    {
        private readonly object? _outer;
        private bool _disposed;
        public Scope(object token)
        {
            _outer = _current;
            _current = token;
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _current = _outer;
        }
    }
}

// JJFlex patch: both adapters serialize identity selection and delivery on this gate.
// No socket wait holds it. Radio's teardown uses the same gate, so an old callback
// cannot pass a check and then tear down a replacement installed in the gap.
public abstract class CommandCommunicationBase : ICommandCommunication
{
    public object ConnectionSync { get; } = new object();

    // JJFlex patch: write order (MIGRATION.md item 25). One write at a time per
    // adapter, from its question at the bytes to the writer returning, so two LOCAL
    // writes cannot overtake each other between a decision and its bytes (Codex's
    // #596 B4 of the 2026-11-02 junk box: a VOX restore admitted, preempted before
    // its writer, an operator OFF written by the command loop meanwhile, then the
    // restore's ON). Every write takes it, pinned or not, the emergency kill's OFF
    // included: a StreamWriter is not safe for two writers anyway.
    //
    // WHAT HOLDS IT, AND FOR HOW LONG: one Write or WriteAsync, for (a) its pin's
    // AtTheBytes question, which only reads memory, and (b) handing one command
    // line to the stream (AutoFlush: the socket send, which returns once the
    // kernel has buffered the line). Never the dispatch gate's wait: AdmitWrite's
    // question under ConnectionSync, bounded by SerializeBound, is asked BEFORE
    // this gate is taken, and nothing is taken while it is held. The refusal and
    // delivery callbacks run after it is released. One exception, with no wait:
    // a write whose reports are held at the bytes (#1452 repair round 9,
    // CommandWritePin.HoldReportsAtTheBytes) TRIES ConnectionSync under it, and
    // refuses itself when that is not free at once.
    //
    // WHO GOES NEXT (rulings round two, Codex's R2): an URGENT write, a forced OFF
    // (Radio.SendMoxOff and SendTuneOff, marked with CommandWritePin.UrgentWrites),
    // goes before every ordinary write already waiting. So an OFF waits for at
    // most the line in progress when it arrives (and any other OFF ahead of it),
    // never behind an ordinary backlog. Ordinary writes wait while an OFF waits.
    // Only a stalled link (the kernel's send buffer full) makes the line in
    // progress long, and then no write can go out on that connection anyway.
    // The OFF is never exempt from the gate: that would let two writers into
    // one StreamWriter and reopen B4.
    private readonly CommandWriteGate _writeGate = new CommandWriteGate();

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). Take the write gate, an urgent write first.</summary>
    protected void EnterWriteGate()
    {
        var pin = CommandWritePin.Current;
        var hold = CommandWritePin.ReportsHoldNow;
        if (pin != null) pin.HeldRefusal = null;
        if (pin == null || hold == null)
        {
            _writeGate.Enter(CommandWritePin.UrgentNow);
            return;
        }
        HoldReportsForTheBytes(pin, hold, CommandWritePin.UrgentNow);
    }

    /// <summary>
    /// JJFlex patch: write order (MIGRATION.md item 25), reports held at the
    /// bytes (#1452 repair round 9). The write gate for a write in a
    /// <see cref="CommandWritePin.HoldReportsAtTheBytes"/> scope: taken with the
    /// dispatch gate admission kept when it is free; otherwise the dispatch gate
    /// is let go before the write gate is waited for, and then only tried. Not
    /// had, or the pinned connection no longer current, the write is refused at
    /// its bytes (<see cref="AdmitAtTheBytes"/>).
    /// </summary>
    private void HoldReportsForTheBytes(CommandWritePin pin, CommandWritePin.ReportsHold hold, bool urgent)
    {
        if (!(hold.Holds(ConnectionSync) && _writeGate.TryEnter(urgent)))
        {
            // Never wait for an earlier writer holding the dispatch gate: the
            // reader dispatches the radio's reports meanwhile.
            hold.Release();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            _writeGate.Enter(urgent);
            hold.NoteWaited(System.Diagnostics.Stopwatch.GetElapsedTime(start));
            // Under the write gate the dispatch gate is only tried, never waited for.
            if (!System.Threading.Monitor.TryEnter(ConnectionSync))
            {
                pin.HeldRefusal = "the radio's reports could not be held still: a report was being dispatched when its bytes were reached";
                hold.NoteContention(pin.HeldRefusal);
                return;
            }
            hold.Hold(ConnectionSync);
        }
        hold.NoteHeldAtTheBytes();
        if (!ReferenceEquals(CurrentConnection, pin.Connection) || pin.Connection.State != CommandConnectionState.Connected)
            pin.HeldRefusal = "the command connection it was pinned to has changed or ended";
    }

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). Take the write gate off the caller's thread.</summary>
    protected System.Threading.Tasks.Task EnterWriteGateAsync()
    {
        // Reports held at the bytes (#1452 repair round 9) need the writing
        // thread to keep the dispatch gate to its writer's return, which an
        // asynchronous write cannot: let it go here, on the caller's thread, and
        // refuse that write at its bytes.
        var pin = CommandWritePin.Current;
        if (pin != null)
        {
            var hold = CommandWritePin.ReportsHoldNow;
            pin.HeldRefusal = null;
            if (hold != null)
            {
                hold.Release();
                pin.HeldRefusal = "an asynchronous write cannot hold the radio's reports still at its bytes";
            }
        }
        // Urgency read, and an urgent waiter registered, on the caller's thread,
        // before any wait is handed off (rulings round three, Codex's F2).
        return _writeGate.EnterAsync(CommandWritePin.UrgentNow);
    }

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). Let the write gate go, and the dispatch gate held for reports at the bytes first.</summary>
    protected void ExitWriteGate()
    {
        var hold = CommandWritePin.ReportsHoldNow;
        if (hold != null && hold.Holds(ConnectionSync)) hold.Release();
        _writeGate.Exit();
    }

    /// <summary>
    /// JJFlex patch: write order (MIGRATION.md item 25). Called UNDER the write
    /// gate, immediately before the writer: the pin's question at the bytes. True
    /// to write. Refused, nothing is written; the caller reports the refusal to
    /// the pin after releasing the gate (<see cref="ReportRefusal"/>) with
    /// <paramref name="why"/>. A question that throws refuses (fails closed),
    /// except for an unkey of the caller's own carrier, which no unanswerable
    /// question may stop.
    /// </summary>
    protected static bool AdmitAtTheBytes(CommandWritePin? pin, out string? why)
    {
        why = null;
        // Reports held at the bytes (#1452 repair round 9): not held, nothing is asked.
        if (pin?.HeldRefusal is string held)
        {
            why = held;
            return false;
        }
        var question = pin?.AtTheBytes;
        if (question == null) return true;
        try { why = question(); }
        catch (Exception ex)
        {
            // A write whose reports are held at the bytes fails closed (#1452 repair round 9).
            why = pin!.SendWhenUnconfirmed && CommandWritePin.ReportsHoldNow == null ? null
                : "the write's own check at the bytes failed (" + ex.Message + ")";
        }
        return why == null;
    }

    /// <summary>JJFlex patch: write order (MIGRATION.md item 25). A refusal at the bytes, told to the pin outside the write gate.</summary>
    /// <remarks>JJFlex patch (MIGRATION.md item 35): and to the sender, as <see cref="CommandLineOutcome.NotWritten"/>.</remarks>
    protected static void ReportRefusal(CommandWritePin? pin, in CommandLine line, string why)
    {
        line.Ticket?.Tell(CommandLineOutcome.NotWritten, why);
        pin?.Refuse(why);
    }

    // JJFlex patch: one admission for every command line (MIGRATION.md item 35).

    private static CommandLineAdmission? s_lineAdmission;

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35). The app's question of every command
    /// line, asked under the write gate after the pin's question at the bytes;
    /// null asks nothing. Set once by the app.
    /// </summary>
    public static CommandLineAdmission? LineAdmission
    {
        get => System.Threading.Volatile.Read(ref s_lineAdmission);
        set => System.Threading.Volatile.Write(ref s_lineAdmission, value);
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35). The line <paramref name="msg"/> as it
    /// will be asked about, with <paramref name="connection"/>, this thread's
    /// authority, its urgency and its pin's unkey flag, all read now, on the
    /// calling thread, before any await.
    /// </summary>
    /// <remarks>
    /// Repair round fifteen: and the write's outcome ticket
    /// (<see cref="CommandLineTicket"/>), bound now: the innermost open
    /// sender's scope if no line has begun in it yet, and every open watch
    /// with no line yet. So a write nested in another's callbacks, begun after
    /// the outer line, is told to its own sender and no one else's.
    /// </remarks>
    protected static CommandLine LineFor(CommandConnection? connection, string msg) =>
        new CommandLine(connection, msg, CommandWriteAuthority.Current, CommandWritePin.UrgentNow,
            CommandWritePin.Current?.SendWhenUnconfirmed == true, Environment.CurrentManagedThreadId, BindTicket());

    /// <summary>
    /// JJFlex patch (MIGRATION.md items 25 and 35). Called UNDER the write gate,
    /// immediately before the writer: the pin's question at the bytes
    /// (<see cref="AdmitAtTheBytes(CommandWritePin?, out string?)"/>, unchanged),
    /// then the line's admission (<see cref="LineAdmission"/>). True to write.
    /// An admission that throws refuses, except for an urgent write or an unkey
    /// of the caller's own carrier, which no unanswerable question may stop.
    /// </summary>
    protected static bool AdmitAtTheBytes(CommandWritePin? pin, in CommandLine line, out string? why)
    {
        if (!AdmitAtTheBytes(pin, out why)) return false;
        var admission = LineAdmission;
        if (admission == null) return true;
        try { why = admission(in line); }
        catch (Exception ex)
        {
            // Never an OFF (item 35's first guarantee): an urgent write, an unkey of
            // the caller's own carrier, or a stop goes whatever the question did.
            // A compound line goes only when every command in it is a stop (repair
            // round fifteen): a stop never authorises another command with it.
            bool stop;
            try { stop = line.GoesWhateverTheAnswer; }
            catch { stop = (line.Urgent || line.Unkey) && !line.IsCompound; }
            why = stop ? null : "the command's admission failed (" + ex.Message + ")";
        }
        return why == null;
    }

    // JJFlex patch (MIGRATION.md item 35, repair round fifteen): each outcome
    // belongs to the write that made it. Until round fifteen one thread-static
    // slot held "this thread's last line", so a send nested in a pin's refusal
    // or written callback (which run after the outer line's outcome is noted)
    // reset and overwrote it, and the outer SendCommand read the nested line's
    // Written as its own (Codex's eighteenth recheck). Now each write carries a
    // ticket bound at its start (LineFor), and only its own sender's scope and
    // its own first-line watches hear it.
    [ThreadStatic] private static CommandLineOutcomeScope? t_scope;
    [ThreadStatic] private static System.Collections.Generic.List<FirstLineWatch>? t_watches;

    private static CommandLineTicket? BindTicket()
    {
        CommandLineOutcomeScope? scope = null;
        var open = t_scope;
        if (open != null && open.Owner == null) scope = open;
        FirstLineWatch[]? watches = null;
        var list = t_watches;
        if (list != null && list.Count > 0)
        {
            watches = list.ToArray();
            foreach (var w in watches) w.Claimed = true;
            list.Clear();   // a watch has its line; it no longer waits for one
        }
        if (scope == null && watches == null) return null;
        var ticket = new CommandLineTicket(scope, watches);
        if (scope != null) scope.Owner = ticket;
        return ticket;
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35, repair round fifteen). Watch for the
    /// first line this thread begins from now (<see cref="FirstLineWatch"/>).
    /// Dispose the watch when done.
    /// </summary>
    public static FirstLineWatch WatchFirstLine()
    {
        var watch = new FirstLineWatch();
        (t_watches ??= new System.Collections.Generic.List<FirstLineWatch>()).Add(watch);
        return watch;
    }

    internal static void CloseWatch(FirstLineWatch watch)
    {
        if (!watch.Claimed) t_watches?.Remove(watch);
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35). Open this thread's sender scope for
    /// a synchronous Write: the first line begun while it is innermost is its
    /// line. Close it with <see cref="TakeLineOutcome(CommandLineOutcomeScope, out string?)"/>.
    /// </summary>
    public static CommandLineOutcomeScope BeginLineOutcome() => t_scope = new CommandLineOutcomeScope(t_scope);

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35). Close <paramref name="scope"/> (and
    /// any scope left open inside it) and read its line's outcome, as its
    /// adapter reported it after letting the write gate go, and why when it was
    /// not written or failed.
    /// </summary>
    public static CommandLineOutcome TakeLineOutcome(CommandLineOutcomeScope scope, out string? why)
    {
        CloseScope(scope);
        return scope.Outcome(out why);
    }

    /// <summary>JJFlex patch (MIGRATION.md item 35). Close this thread's innermost sender scope and read it; None with no scope open.</summary>
    public static CommandLineOutcome TakeLineOutcome(out string? why)
    {
        var scope = t_scope;
        if (scope == null) { why = null; return CommandLineOutcome.None; }
        return TakeLineOutcome(scope, out why);
    }

    internal static void CloseScope(CommandLineOutcomeScope scope)
    {
        if (scope.Closed) return;
        // Only a scope on this thread's chain is unwound; one closed elsewhere is just marked.
        for (var s = t_scope; s != null; s = s.Outer)
        {
            if (!ReferenceEquals(s, scope)) continue;
            for (var inner = t_scope; inner != null && !ReferenceEquals(inner, scope); inner = inner.Outer) inner.Closed = true;
            t_scope = scope.Outer;
            break;
        }
        scope.Closed = true;
    }

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 35). Nothing was written because the
    /// attempt had no writer or was no longer connected: told to the pin as a
    /// failed write (item 22, unchanged), and to the sender as not written.
    /// </summary>
    protected static void ReportNotWritten(CommandWritePin? pin, in CommandLine line, string why)
    {
        line.Ticket?.Tell(CommandLineOutcome.NotWritten, why);
        pin?.Delivered(false, why);
    }
    public CommandConnection? CurrentConnection { get; private set; }
    public bool IsConnected => CurrentConnection?.State == CommandConnectionState.Connected;
    public abstract System.Net.IPAddress? LocalIp { get; set; }
    public bool Connect(System.Net.IPAddress radioIp, int radioPort = 4992, int srcPort = 0) =>
        Connect(radioIp, radioPort, srcPort, out _);
    public abstract bool Connect(System.Net.IPAddress radioIp, int radioPort, int srcPort, out CommandConnection? connection);
    public abstract void Disconnect();
    public abstract void Write(string msg);

    /// <summary>
    /// JJFlex patch (MIGRATION.md item 22): each adapter reports a pinned write's
    /// outcome AFTER its writer, against the pin that was current when the write
    /// began. <paramref name="ok"/> false (no writer, a writer that threw) refuses the
    /// pin, so the caller knows the command did not go out.
    /// </summary>
    /// <remarks>JJFlex patch (MIGRATION.md item 35): and to the sender, as written or failed.</remarks>
    protected static void ReportWrite(CommandWritePin? pin, in CommandLine line, bool ok, string? why = null)
    {
        line.Ticket?.Tell(ok ? CommandLineOutcome.Written : CommandLineOutcome.Failed, ok ? null : why ?? "the write failed");
        pin?.Delivered(ok, why);
    }

    /// <summary>JJFlex patch (MIGRATION.md item 22): the pin current on this thread, for an adapter to report its write against.</summary>
    protected static CommandWritePin? CurrentPin => CommandWritePin.Current;

    /// <summary>
    /// JJFlex patch: write-time gate (MIGRATION.md item 21). Called by each
    /// adapter's Write with the connection of the attempt it is about to write
    /// through. True to write. An unpinned write is always admitted.
    /// </summary>
    protected bool AdmitWrite(CommandConnection? target, in CommandLine line)
    {
        var pin = CommandWritePin.Current;
        if (pin == null) return true;
        if (!ReferenceEquals(target, pin.Connection))
        {
            const string moved = "the command connection it was pinned to is no longer the one being written";
            line.Ticket?.Tell(CommandLineOutcome.NotWritten, pin.Refusal ?? moved);   // JJFlex patch (MIGRATION.md item 35)
            pin.Refuse(moved);
            return false;
        }
        if (target!.State != CommandConnectionState.Connected)
        {
            const string ended = "the command connection it was pinned to has ended";
            line.Ticket?.Tell(CommandLineOutcome.NotWritten, pin.Refusal ?? ended);   // JJFlex patch (MIGRATION.md item 35)
            pin.Refuse(ended);
            return false;
        }
        var predicate = pin.Predicate;
        // JJFlex patch: write order (MIGRATION.md item 25), reports held at the
        // bytes (#1452 repair round 9): such a write takes the dispatch gate here
        // even with no predicate, refuses on contention, and, admitted, keeps it.
        var hold = CommandWritePin.ReportsHoldNow;
        if (predicate != null || hold != null)
        {
            string? why;
            if (!System.Threading.Monitor.TryEnter(ConnectionSync, CommandWritePin.SerializeBound))
            {
                if (hold != null)
                {
                    why = "the radio's reports could not be held still: a report was being dispatched when it was admitted";
                    hold.NoteContention(why);
                }
                // An unkey of our own carrier is never refused by contention: it asks
                // its question without the gate, and only a positive answer refuses.
                else if (pin.SendWhenUnconfirmed)
                {
                    try { why = predicate!(); }
                    catch { why = null; }
                }
                else why = "the radio's reports could not be read in time to confirm the write";
            }
            else
            {
                bool keep = false;
                try
                {
                    // Under the gate the reader dispatches under: a report it has
                    // dispatched is seen, and none is dispatched while this decides.
                    why = !ReferenceEquals(CurrentConnection, target) || target.State != CommandConnectionState.Connected
                        ? "the command connection it was pinned to has changed or ended"
                        : predicate?.Invoke();
                    keep = why == null && hold != null;
                }
                catch (Exception ex)
                {
                    why = pin.SendWhenUnconfirmed && hold == null ? null : "the write's own check failed (" + ex.Message + ")";
                }
                finally
                {
                    // Kept to the writer's return for reports held at the bytes;
                    // EnterWriteGate lets it go before any wait for the write gate.
                    if (keep) hold!.Hold(ConnectionSync);
                    else System.Threading.Monitor.Exit(ConnectionSync);
                }
            }
            if (why != null)
            {
                line.Ticket?.Tell(CommandLineOutcome.NotWritten, pin.Refusal ?? why);   // JJFlex patch (MIGRATION.md item 35)
                pin.Refuse(why);
                return false;
            }
        }
        pin.Admit();
        return true;
    }

    public event Action<CommandConnectionChanged>? ConnectionChanged;
    public event Action<CommandDataReceived>? DataReceived;
    public event TcpCommandCommunication.IsConnectedChangedEventHandler? IsConnectedChanged;
    public event TcpCommandCommunication.TcpDataReceivedReadyEventHandler? DataReceivedReady;

    protected CommandConnection BeginConnection()
    {
        lock (ConnectionSync)
        {
            if (CurrentConnection != null && CurrentConnection.State != CommandConnectionState.Disconnected)
                throw new InvalidOperationException("A command connection is already active.");
            var connection = new CommandConnection();
            CurrentConnection = connection;
            ConnectionChanged?.Invoke(new CommandConnectionChanged(connection, connection.State));
            return connection;
        }
    }

    protected bool PublishConnected(CommandConnection connection)
    {
        lock (ConnectionSync)
        {
            if (!ReferenceEquals(CurrentConnection, connection) || connection.State != CommandConnectionState.Connecting)
                return false;
            connection.WasConnected = true;
            connection.State = CommandConnectionState.Connected;
            ConnectionChanged?.Invoke(new CommandConnectionChanged(connection, connection.State));
            if (ReferenceEquals(CurrentConnection, connection) && connection.State == CommandConnectionState.Connected)
                IsConnectedChanged?.Invoke(true);
            return connection.State == CommandConnectionState.Connected;
        }
    }

    protected void PublishDisconnected(CommandConnection connection)
    {
        lock (ConnectionSync)
        {
            if (!ReferenceEquals(CurrentConnection, connection) || connection.State == CommandConnectionState.Disconnected)
                return;
            connection.State = CommandConnectionState.Disconnected;
            ConnectionChanged?.Invoke(new CommandConnectionChanged(connection, connection.State));
            IsConnectedChanged?.Invoke(false);
        }
    }

    protected void PublishData(CommandConnection connection, string text)
    {
        lock (ConnectionSync)
        {
            if (!ReferenceEquals(CurrentConnection, connection) || connection.State == CommandConnectionState.Disconnected)
                return;
            DataReceived?.Invoke(new CommandDataReceived(connection, text));
            DataReceivedReady?.Invoke(text);
        }
    }
}
