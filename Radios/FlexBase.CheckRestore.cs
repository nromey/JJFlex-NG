using System;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

public partial class FlexBase
{
    private CheckRestorations? _checkRestorations;
    private readonly object _checkRestorationsGate = new();

    /// <summary>
    /// What any Audio Check changed on this radio, and the duty to put it back
    /// (#835, fix round 3). It belongs to the radio, so a check whose session
    /// ended or whose window closed still has its restores carried out and
    /// waited for. Restores run only while this radio reports receive.
    /// </summary>
    public CheckRestorations CheckRestorations
    {
        get
        {
            lock (_checkRestorationsGate)
            {
                if (_checkRestorations != null) return _checkRestorations;
                // Our own cached Mox is NOT enough (fix round 2026-10-28): FlexLib
                // flips it the moment WE ask for the unkey, before the radio has
                // done anything. The radio's own interlock report decides too.
                var owner = new CheckRestorations(() => Transmit || RadioInterlockReportsTransmit);
                // The receive report is the fast road; the owner's own slow poll
                // covers a report that never reaches this subscriber.
                TransmitChange += (_, transmitting) => { if (!transmitting) owner.Kick(); };
                return _checkRestorations = owner;
            }
        }
    }

    /// <summary>
    /// True while the RADIO's own interlock report says it is keyed or on its
    /// way into or out of transmit (#835, fix round 2026-10-28). Unlike
    /// <see cref="Transmit"/>, nothing on this side sets it: FlexLib's Mox
    /// cache flips the moment we ask for an unkey, while the interlock moves
    /// only when the radio says so. A missing radio or an unknown state reads
    /// as not keyed, which is what the cached Mox already covered.
    /// </summary>
    public bool RadioInterlockReportsTransmit
    {
        get
        {
            var radio = theRadio;
            if (radio == null) return false;
            return radio.InterlockState is Flex.Smoothlake.FlexLib.InterlockState.PTTRequested
                or Flex.Smoothlake.FlexLib.InterlockState.Transmitting
                or Flex.Smoothlake.FlexLib.InterlockState.UnkeyRequested;
        }
    }

    /// <summary>
    /// After a teardown's restore writes have left the command queue, ask the
    /// radio to answer a <c>ping</c> (#835, fix round 2026-10-28). The radio
    /// answers commands in the order it received them, so its answer means it
    /// has processed every write sent before it; "completed" then rests on the
    /// radio's word, not on our queue having handed the writes to the socket.
    /// False when there is no radio, the send is refused, the answer is a
    /// rejection, or none comes inside <paramref name="bound"/>.
    /// </summary>
    public async Task<bool> ConfirmWritesReachedRadioAsync(TimeSpan bound)
    {
        var radio = theRadio;
        if (radio == null) return false;
        var answered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // NOT a bare "ping" (Codex round 1): FlexLib's SendCommand, whenever any
        // telnet trace topic is selected, takes the first word with
        // Substring(0, IndexOf(' ')) and throws on a one-word command. Status
        // taps hold topics (an IQ take; a send piece's PTT-source watch), so a
        // teardown during one would have been refused before the socket. This
        // is the form FlexLib's own keepalive sends, which the radio answers.
        string ping = "ping ms_timestamp=" + (Environment.TickCount64 & 0x7FFFFFFF).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string? refusal = SendRadioCommandWithReply(radio, ping, reply => answered.TrySetResult(reply.Acknowledged));
        if (refusal != null)
        {
            Tracing.TraceLine("Check restore: the radio was not asked to confirm: " + refusal, System.Diagnostics.TraceLevel.Warning);
            return false;
        }
        var finished = await Task.WhenAny(answered.Task, Task.Delay(bound)).ConfigureAwait(false);
        bool ok = ReferenceEquals(finished, answered.Task) && answered.Task.Result;
        Tracing.TraceLine("Check restore: the radio " + (ok ? "answered after the restore writes" : "did not confirm the restore writes"),
            ok ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);
        return ok;
    }

    private Task<AudioCheckTeardownResult>? _checkTeardown;
    private int _checkTeardownHolders;
    private readonly object _checkTeardownGate = new();

    /// <summary>
    /// True from the moment a teardown starts putting this radio's checks back
    /// until it has finished (#835, fix round 3). While it is true, no new
    /// check may start and the app keys nothing: a teardown that waits must not
    /// let a fresh transmission in behind its own barrier.
    /// </summary>
    public bool TeardownInProgress { get { lock (_checkTeardownGate) return _checkTeardown != null || _checkTeardownHolders > 0; } }

    /// <summary>
    /// Before this radio is torn down on purpose, shut admission: no check may
    /// start and the app keys nothing until every caller has called
    /// <see cref="EndCheckTeardown"/>. A second teardown while one is running
    /// JOINS it (<see cref="SettleChecksForTeardownAsync"/> returns the same
    /// task) rather than starting another.
    /// </summary>
    /// <remarks>
    /// Every caller holds admission shut until it calls
    /// <see cref="EndCheckTeardown"/>, not merely until the task completes, so
    /// a caller still unwinding its wait cannot let input in between the
    /// result and its own next step (disposing the rig).
    /// </remarks>
    public void BeginCheckTeardown()
    {
        // Admission is shut HERE, synchronously, before anything ends or waits.
        lock (_checkTeardownGate) _checkTeardownHolders++;
    }

    /// <summary>
    /// Start settling (or join the settle already running): release every held
    /// restore, then wait, bounded, for all of them and for the command queue.
    /// Call after <see cref="BeginCheckTeardown"/> and after ending whatever is
    /// running, so everything it registers is in the owner first.
    /// </summary>
    public Task<AudioCheckTeardownResult> SettleChecksForTeardownAsync(TimeSpan bound)
    {
        lock (_checkTeardownGate)
        {
            if (_checkTeardown != null) return _checkTeardown;
            // Every disconnect comes through here (fix round 4, must-fix). With
            // no start in flight and nothing to put back there is nothing to
            // wait for: no drain, no wait, and so nothing for the caller to
            // say. A drain on a queue already stopped would otherwise fail and
            // tell the operator a check that never ran was not put back.
            if (_checkRestorations?.HasWork != true)
                return Task.FromResult(new AudioCheckTeardownResult(true, "nothing-to-restore"));
            var run = new TaskCompletionSource<AudioCheckTeardownResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _checkTeardown = run.Task;
            _ = RunSettleAsync(bound, run);
            return run.Task;
        }
    }

    /// <summary>This caller is done waiting. Admission reopens when every caller is done and the settle has finished.</summary>
    public void EndCheckTeardown()
    {
        lock (_checkTeardownGate)
        {
            if (_checkTeardownHolders > 0) _checkTeardownHolders--;
            if (_checkTeardownHolders == 0 && _checkTeardown?.IsCompleted == true) _checkTeardown = null;
        }
    }

    private async Task RunSettleAsync(TimeSpan bound, TaskCompletionSource<AudioCheckTeardownResult> run)
    {
        AudioCheckTeardownResult result;
        // This settle's own reading of what is not put back; until it is taken,
        // nothing can be said to be owed or not (round 1030 repair TD, D2).
        lock (_checkPutBackGate) _settleNotPutBack = null;
        try
        {
            await Task.Yield();
            var owner = CheckRestorations;
            owner.BeginReleasingEverything();
            try
            {
                result = await AudioCheckTeardown.RunAsync(
                    settled: owner.CompletionAsync,
                    withheld: () => owner.WithheldByTransmit,
                    drain: DrainCommandQueueAsync,
                    bound: bound,
                    confirm: ConfirmWritesReachedRadioAsync).ConfigureAwait(false);
            }
            finally { owner.EndReleasingEverything(); }
            // Read before ClearFinished forgets the failed entries: the reminder
            // at the disconnect decides from what is owed, not from the stage.
            var notPutBack = owner.NotPutBackNow();
            lock (_checkPutBackGate) _settleNotPutBack = notPutBack;
            owner.ClearFinished();
        }
        catch (Exception ex)
        {
            JJTrace.Tracing.TraceLine("SettleChecksForTeardownAsync: " + ex, System.Diagnostics.TraceLevel.Error);
            result = new AudioCheckTeardownResult(false, "failed");
        }
        // Admission reopens only through EndCheckTeardown, once every caller
        // has finished waiting (the retry ladder can unwire and rewire the
        // same radio; a radio being closed is disposed straight after).
        run.TrySetResult(result);
        lock (_checkTeardownGate) if (_checkTeardownHolders == 0) _checkTeardown = null;
    }

    /// <summary>
    /// Run restore writes so that each QUEUED write asks the radio again at
    /// the moment it runs (#835, fix round 4): <paramref name="writes"/> calls
    /// ordinary setters, which enqueue; under the ambient
    /// <see cref="StationConnect.QueuedWriteGate"/> each of those is refused at
    /// its run if the radio then reports transmit. Waits for the queue to reach
    /// them, then says what happened: Done, Retry (a write met a transmitting
    /// radio; the owner waits for receive and runs the whole set again, which
    /// is why every set must be safe to repeat), or Failed (a write threw, or the
    /// queue never reached them).
    /// </summary>
    /// <remarks>
    /// Before this, the owner asked the radio before an entry and the entry's
    /// setters then queued writes that went out unasked, so a hardware line or
    /// VOX keying in between got the operator's power while keyed.
    /// <para>
    /// The question at the run is the owner's own: our cached Mox OR the
    /// radio's interlock (fix round 1030, after Codex's B2 on the put-back).
    /// Until then it asked only Mox, which FlexLib flips the moment we ask and
    /// which never sees a key that is not ours, so a write could meet a
    /// hardware key with Mox still false and go out.
    /// </para>
    /// </remarks>
    public async Task<RestoreOutcome> RestoreWritesAtReceiveAsync(string name, Action writes)
    {
        // Each write's own reply decides (round 1030 repairs, after Codex's B3):
        // while this is open, the setters' writes go out through the
        // reply-bearing path (EnqueueSettingWrite), and Done needs every one of
        // them acknowledged. Until then a write counted as done once the queue
        // had run it, and the teardown's one ping, which proves the radio
        // processed the writes and not that it took them, called it restored.
        var replies = RestoreWriteReplies.Open();
        var gate = StationConnect.QueuedWriteGate.Open(RestoreRefusalAtRun);
        try { writes(); }
        finally { gate.Dispose(); replies.Dispose(); }
        if (!await DrainCommandQueueAsync(RestoreWriteWait).ConfigureAwait(false))
        {
            Tracing.TraceLine("Check restore " + name + ": the command queue did not reach its writes", System.Diagnostics.TraceLevel.Warning);
            return RestoreOutcome.Failed;
        }
        if (gate.Refused > 0) return RestoreOutcome.Retry;
        if (gate.Threw > 0) return RestoreOutcome.Failed;
        string failure = await replies.FirstFailureAsync(RestoreWriteWait).ConfigureAwait(false);
        if (failure != null)
        {
            Tracing.TraceLine("Check restore " + name + ": NOT restored, " + failure, System.Diagnostics.TraceLevel.Warning);
            return RestoreOutcome.Failed;
        }
        replies.RunDone();
        return RestoreOutcome.Done;
    }

    /// <summary>
    /// The question every check restore asks at the moment its queued write
    /// runs: our Mox or the radio's interlock (the restore owner's own
    /// question). Null means the write may go; otherwise why it may not.
    /// Shared by <see cref="RestoreWritesAtReceiveAsync"/>'s gate and the
    /// Loopback ending's own queued sends (Codex round 2, R2-B1).
    /// </summary>
    private string RestoreRefusalAtRun() =>
        Transmit ? "the radio reports transmit"
        : RadioInterlockReportsTransmit ? "the radio's interlock reports transmit"
        : null;

    /// <summary>
    /// Queue a radio write the way a setter always has, through
    /// <paramref name="viaSetter"/>. While a restore is collecting replies on
    /// this thread (<see cref="RestoreWritesAtReceiveAsync"/>), the write goes
    /// out instead as <paramref name="command"/>, the command FlexLib's setter
    /// would send, through the reply-bearing path, and the restore waits for
    /// that reply. FlexLib's setter discards the reply and caches the value
    /// before the radio has taken it, so it cannot tell a rejection from a
    /// success; the raw command leaves FlexLib's cache to the radio's own
    /// report. The queue's run-time transmit refusal applies either way.
    /// </summary>
    /// <remarks>
    /// <paramref name="write"/> carries the command and the status form the
    /// radio would echo it in. On the radio's success reply that value goes into
    /// FlexLib's cache through <see cref="Listenback.FlexLibRestoreCache"/>, as
    /// the take's restores do (fix round 2026-10-29, item 1): the radio does not
    /// echo every write to the client that made it, and a raw write leaves
    /// FlexLib's cache where it was. Codex's round-2 check (2026-10-30) found the
    /// cost: a monitor restored ON with no echo still read OFF, so the next send
    /// "found" it off, turned it on, and at its end turned it OFF.
    /// </remarks>
    private void EnqueueSettingWrite(FunctionDel viaSetter, Listenback.SavedRadioSetting write, string name = null)
    {
        var replies = RestoreWriteReplies.Ambient;
        if (replies == null) { q.Enqueue(viaSetter, name); return; }
        q.Enqueue((FunctionDel)(() => SendRestoreWrite(replies, write)), name);
    }

    /// <summary>A write's command and the status form the radio echoes it in, for <see cref="EnqueueSettingWrite"/> and the put-back.</summary>
    private static Listenback.SavedRadioSetting RadioWrite(string name, string command, string statusPrefix, string statusKey, string value) =>
        new(name, value, command, statusPrefix, statusKey);

    /// <summary>On the command loop: send one restore write with its reply, make FlexLib's cache true on acceptance, and give the reply to the restore waiting for it.</summary>
    private void SendRestoreWrite(RestoreWriteReplies replies, Listenback.SavedRadioSetting write)
    {
        var radio = theRadio;
        var reply = new TaskCompletionSource<StationConnect.CommandReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        string command = write.RestoreCommand;
        string cachedBefore = Listenback.FlexLibRestoreCache.Read(radio, write);
        var ticket = PowerWriteGoingOut(write);
        string refusal = SendRadioCommandWithReplyAs(radio, command, r =>
        {
            if (r.Acknowledged) { NoteRadioTookPower(write, ticket); AcceptIntoFlexLibCache(radio, write, cachedBefore, replies.Who); }
            else NotePowerWriteAnswered(ticket);
            replies.Observe(command, r, null);
            reply.TrySetResult(r);
        }, checksOwn: false, out bool mayHaveGone);
        // A send that threw may have reached the radio: its power stays counted as
        // possibly on it until its own late answer or a newer write. The restore is
        // told it was not confirmed either way, so a throw is never a restore done.
        if (refusal != null && !mayHaveGone) NotePowerWriteAnswered(ticket);
        if (refusal != null)
        {
            replies.NotSent(command, refusal, mayHaveGone);
            replies.Observe(command, null, WriteNotSent(command, refusal, mayHaveGone));
        }
        else replies.Sent(command, reply.Task);
    }

    /// <summary>After the radio accepted <paramref name="write"/>: its value into FlexLib's cache, traced. Never throws.</summary>
    private static void AcceptIntoFlexLibCache(Radio radio, Listenback.SavedRadioSetting write, string cachedBefore, string who)
    {
        string note;
        try { note = PublishIntoFlexLibCache(radio, write, cachedBefore); }
        catch (Exception ex) { note = "cache-update-failed: " + ex.Message; }
        Tracing.TraceLine(who + " '" + write.RestoreCommand + "' accepted; FlexLib cache " + note, System.Diagnostics.TraceLevel.Info);
    }

    /// <summary>
    /// The replies a restore's writes are owed, collected on the restoring
    /// thread while <see cref="RestoreWritesAtReceiveAsync"/> runs its setters.
    /// </summary>
    private sealed class RestoreWriteReplies : IDisposable
    {
        [ThreadStatic] private static RestoreWriteReplies t_ambient;
        private readonly RestoreWriteReplies _previous;
        private readonly object _gate = new();
        private readonly System.Collections.Generic.List<(string Command, Task<StationConnect.CommandReply> Reply)> _sent = new();
        private string _notSent;

        private RestoreWriteReplies(string who) { _previous = t_ambient; t_ambient = this; Who = who; }

        internal static RestoreWriteReplies Open() => new("Check restore");

        /// <summary>
        /// The same reply-bearing writes for the transmit holds (#1161, repair
        /// round 1, item 4): a hold's power write leaves FlexLib's cache, and so
        /// the power the backstop reads, where the radio last reported it until
        /// the radio accepts the write. <paramref name="observer"/> is told of each
        /// write's outcome as it happens, on the thread that delivers it: the
        /// command, then the reply, or null and <see cref="WriteNotSent"/>'s words.
        /// </summary>
        internal static RestoreWriteReplies OpenForHold(Action<string, StationConnect.CommandReply, string> observer) =>
            new("Transmit hold") { _observer = observer };

        /// <summary>Whose writes these are, for the cache trace.</summary>
        internal string Who { get; }

        /// <summary>A transmit hold's own writes, as against a check's put-back.</summary>
        internal bool ForHold => _observer != null;

        private Action<string, StationConnect.CommandReply, string> _observer;

        internal void Observe(string command, StationConnect.CommandReply reply, string notSent)
        {
            try { _observer?.Invoke(command, reply, notSent); }
            catch (Exception ex) { Tracing.TraceLine(Who + ": a write's observer threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
        }
        internal static RestoreWriteReplies Ambient => t_ambient;
        public void Dispose() { if (ReferenceEquals(t_ambient, this)) t_ambient = _previous; }

        internal void Sent(string command, Task<StationConnect.CommandReply> reply) { lock (_gate) _sent.Add((command, reply)); }

        private Action _done;

        /// <summary>Run <paramref name="action"/> only if this restore ends Done: every write sent and accepted.</summary>
        internal void OnDone(Action action) { lock (_gate) _done += action; }

        internal void RunDone()
        {
            Action done;
            lock (_gate) done = _done;
            try { done?.Invoke(); }
            catch (Exception ex) { Tracing.TraceLine("Check restore: an on-done action threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
        }
        internal void NotSent(string command, string why, bool mayHaveGone = false) { lock (_gate) _notSent ??= WriteNotSent(command, why, mayHaveGone); }

        /// <summary>Null when every write was sent and the radio acknowledged each; otherwise the first reason it was not.</summary>
        /// <param name="alreadySet">Asked of a reply that is not success (#1444,
        /// repair round three): true counts it as accepted. The check's power
        /// writes pass their claim's judgement of the radio's "already set"
        /// answer; null for every other caller.</param>
        internal async Task<string> FirstFailureAsync(TimeSpan bound, Func<string, uint, bool> alreadySet = null)
        {
            (string Command, Task<StationConnect.CommandReply> Reply)[] sent;
            lock (_gate)
            {
                if (_notSent != null) return _notSent;
                sent = _sent.ToArray();
            }
            var deadline = DateTime.UtcNow + bound;
            foreach (var (command, reply) in sent)
            {
                var left = deadline - DateTime.UtcNow;
                if (left > TimeSpan.Zero) await Task.WhenAny(reply, Task.Delay(left)).ConfigureAwait(false);
                if (!reply.IsCompletedSuccessfully) return WriteNotAnswered(command);
                var r = reply.Result;
                if (!r.Acknowledged && alreadySet?.Invoke(command, r.Code) != true) return WriteRejected(command, r);
            }
            return null;
        }
    }

    /// <summary>The trace words for a write that was refused before it went, or whose send threw and may have gone anyway (#1481).</summary>
    private static string WriteNotSent(string command, string why, bool mayHaveGone) =>
        "'" + command + (mayHaveGone ? "' may not have been sent: " : "' was not sent: ") + why;

    /// <summary>The trace words for a write the radio never answered; shared by the put-back and the check's own restores.</summary>
    private static string WriteNotAnswered(string command) => "'" + command + "' went out and the radio did not answer it";

    /// <summary>The trace words for a write the radio rejected, with its code; shared by the put-back and the check's own restores.</summary>
    private static string WriteRejected(string command, StationConnect.CommandReply reply) =>
        "the radio rejected '" + command + "' (" + reply.Code.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)
            + (reply.Text.Length > 0 ? " " + reply.Text : "") + ")";

    /// <summary>
    /// An armed test tone or reference moved the transmit input to this
    /// computer; put it back through the restore owner (#835, fix round 5), so
    /// a teardown waits for the write rather than letting it be stranded in a
    /// command queue that is about to stop. Asked again at its run, like every
    /// restore here.
    /// </summary>
    public CheckRestorations.Entry RestoreTransmitInputAfterInjection(string had) =>
        CheckRestorations.Register("injected source: transmit input", () => RestoreWritesAtReceiveAsync("transmit input", () =>
        {
            using (AppInitiatedSettingChanges()) MicSource = had;
        }));

    /// <summary>How long a set of restore writes may take to reach the radio.</summary>
    internal TimeSpan RestoreWriteWait { get; set; } = TimeSpan.FromSeconds(5);

    // ── The admission boundary (#835, fix round 4) ──────────────────────
    //
    // While TeardownInProgress, nothing APP-INITIATED may key this radio or
    // start a transmit-side resource, whichever door it came through. The
    // refusal lives HERE, at the chokepoints every such door ends at, not in
    // the doors: round 3 refused only in the PTT controller's PttDown and
    // ToggleLock, and voice messages (Transmit, TxFileStartForVox), tune
    // (TxTune), CW (SendCW, and the queued senders) and the IQ bench starts
    // (StartListenbackAsync) walked straight past it.
    //
    // THE CHOKEPOINTS: Transmit going true (and again when its queued write
    // runs), TxTune going true (likewise), FlexTunerOn going true (and its
    // queued TXTune and ATUTuneStart writes at their run), SendCW (both forms,
    // and the queued CW senders at their run), TxFileStart, TxFileStartForVox,
    // TxToneStart and TxToneStartAsync, and StartListenbackAsync. An UNKEY is
    // never refused: Transmit false, TxTune false, FlexTunerOn false and the
    // tuner bypass always pass.
    //
    // SWEPT in fix round 5 for raw writes that bypass these: every
    // theRadio.Mox, theRadio.TXTune and ATUTuneStart write in FlexBase, every
    // cwx.Send, the transmit-file and tone starts, and raw command strings
    // that key (xmit, transmit tune, atu start, cwx). The only raw ones were
    // the Transmit and TxTune setters themselves (guarded) and FlexTunerOn's
    // two queued writes (now guarded). TransmitKillSwitch.RaiseCarrier, used
    // by the Fixer, goes through the Transmit and TxTune setters.
    //
    // The no-callsign gate (#335, FlexBase.CallsignGate.cs) refuses at the
    // same keying chokepoints, right after this one: transmit, tune, the
    // tuner, both SendCW forms and TxFileStartForVox.
    //
    // ANY NEW SEND MUST END AT ONE OF THESE. A sender that keys the radio some
    // other way (a new FlexLib property, a raw command) has to add the same
    // refusal at its own write, or it reopens the hole this closes. Upper
    // doors keep their own refusals where they have better words to say
    // (PttSafetyController, Check your audio's Start); this one also speaks,
    // throttled, so a door with no refusal of its own is not silent.

    private long _lastTeardownRefusalSpokenMs;

    /// <summary>True, traced and spoken, when a teardown holds admission and <paramref name="what"/> would start a transmission or a resource.</summary>
    internal bool RefusedForCheckTeardown(string what)
    {
        if (!TeardownInProgress) return false;
        Tracing.TraceLine("Refused during an Audio Check teardown: " + what, System.Diagnostics.TraceLevel.Warning);
        long now = Environment.TickCount64;
        if (now - System.Threading.Interlocked.Read(ref _lastTeardownRefusalSpokenMs) > 1500)
        {
            System.Threading.Interlocked.Exchange(ref _lastTeardownRefusalSpokenMs, now);
            // DRAFT PROSE (#835): awaiting Noel.
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.teardown_refuses"), VerbosityLevel.Critical, interrupt: true);
        }
        return true;
    }

    /// <summary>The same question at a queued write's run, traced and not spoken: it was asked for before the teardown began.</summary>
    internal bool TeardownHeldSilently(string what)
    {
        if (!TeardownInProgress) return false;
        Tracing.TraceLine("Held at its run during an Audio Check teardown: " + what, System.Diagnostics.TraceLevel.Warning);
        return true;
    }

    /// <summary>The radio is going: whatever was not put back is abandoned, and said so in the trace.</summary>
    private void DisposeCheckRestorations()
    {
        CheckRestorations? owner;
        lock (_checkRestorationsGate) { owner = _checkRestorations; _checkRestorations = null; }
        owner?.Dispose();
    }
}
