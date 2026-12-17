#nullable enable
using System;
using System.Threading.Tasks;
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
    public async Task<CheckPowerWriteAnswer> CheckPowerWriteAcceptedAsync(string name, Action writes)
    {
        // The writes are always made, as they were before this wait existed, so
        // the check's put-back has the same change to put back whatever the
        // answer; only the judging is new.
        var radio = theRadio;
        var connection = radio?.CurrentCommandConnection;
        string? ConnectionGone() =>
            radio == null || !ReferenceEquals(theRadio, radio) || !radio.Connected
                || !ReferenceEquals(radio.CurrentCommandConnection, connection)
            ? "no radio is connected, or the connection changed before the power write went out"
            : null;

        var replies = RestoreWriteReplies.Open();
        var gate = StationConnect.QueuedWriteGate.Open(ConnectionGone);
        string? threw = null;
        try { writes(); }
        catch (Exception ex) { threw = ex.Message; }
        finally { gate.Dispose(); replies.Dispose(); }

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
        string? failure = await replies.FirstFailureAsync(RestoreWriteWait).ConfigureAwait(false);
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
