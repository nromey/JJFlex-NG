# FlexLib upgrade/Migration notes

This app carries a small, non-breaking shim to enforce TLS 1.2+ without editing vendor FlexLib sources. When you drop in a newer FlexLib, reapply only the items below.

## What to reapply after upgrading FlexLib
1. **Keep the TLS wrapper**: Copy `FlexLib_API/FlexLib/SslClientTls12.cs` into the new FlexLib `FlexLib` folder (adjust the path if the vendor layout changes). This wrapper enforces TLS 1.2/1.3 and mirrors the stock `SslClient` API.
2. **Point TLS command transport to the wrapper**: In `FlexLib_API/FlexLib/TlsCommandCommunication.cs`, replace the `SslClient` field/constructor with `SslClientTls12` (the only code edit inside the vendor tree).
3. **Prefer TLS when available**: In `FlexLib_API/FlexLib/Radio.cs`, keep the small change that chooses `TlsCommandCommunication` whenever `IsWan` is true **or** `PublicTlsPort > 0`. This avoids plaintext when the radio exposes a TLS port.
4. **App-wide TLS floor**: Ensure `ApplicationEvents.vb` is included in the project. It sets `ServicePointManager.SecurityProtocol = Tls12 Or Tls13` at startup so any `HttpWebRequest`/HTTPS calls use modern TLS.
5. **Discovery.Receive race fix (added 2026-04-15)**: In `FlexLib_API/FlexLib/Discovery.cs`, keep the patched `Receive()` method that (a) captures a local `UdpClient` reference at entry, (b) null-guards on entry, (c) catches `ObjectDisposedException` and `SocketException` around `ReceiveAsync`, and (d) only nulls the static `udp` field if it still points at the captured local. Stock FlexLib NREs at line 75 when `Discovery.Start()` fires a second time before a prior `Receive` task has fully terminated (trigger: `apiInit(force=true)` via `LocalRadios()`). Our patch also adds `Debug.WriteLine` traces at task start/exit for future race visibility. See `flexlib-discovery-nre-report.txt` at repo root for the full write-up (reportable upstream to Flex). Remove this patch if/when a FlexLib release ships its own fix.
6. **Firmware short-read patch — 4.1.x ONLY, obsolete in 4.2.x**: 4.1.x's `Private_SendUpdateFile` in `Radio.cs` called `stream.Read(buffer, 0, length)` once and ignored the return value; a short read would stream a partially-zero firmware image. Our patch (commit `7c93c7f8`) looped until full. **4.2.x rewrote firmware upload as `public async Task SendUpdateFile` using `fileStream.CopyToAsync(tcpStream)` — no buffer, no unchecked read — so the patch is structurally unnecessary there.** If you ever downgrade back to a 4.1.x tree, re-apply it. Note the 4.2.x signature change (`void` → `async Task`). **4.3.19 split it in two:** `SendUpdateFileOrThrow` does the work and faults on every failure, and `SendUpdateFile` became a wrapper that swallows them all, including a radio refusing `file filename` or `file upload`, which 4.2.20 still let fault. So `FlexBase.BeginFirmwareUpdate` calls `SendUpdateFileOrThrow`, and settles EVERY outcome once (it used to say an `OnlyOnFaulted` continuation; that went at Sprint 45 Track H6). A failure before any of the image could reach the radio (missing image, refused file command, a command never sent, an unparseable upload port) is said as not sent and ends the watcher at once, in any phase; a failure during the transfer is said as uncertain, because some or all of the image may have arrived, and the watcher keeps watching; so is a watcher that gives up with the send pending or broken off. `SendUpdateFileOrThrow` checks nothing about the image, so `FlexBase` refuses one whose file name says it is for another family of radio, before any file command. One firmware attempt per radio at a time: it holds the radio until FlexLib's send task has settled AND its watch has ended or never started, and letting go is the last thing it does, so only one attempt can ever speak or change state for a radio. No clock frees one, because `SendUpdateFileOrThrow` takes no cancellation and its two replies have no timeout; nor does a disconnect, because a reply `ParseReply` has already taken out of `_replyTable` can still resume the send after the table is cleared. A send stranded that way holds its radio until the app is restarted, and the refusal says so. **If an upgrade gives the send a cancellation token or its replies a timeout, use it and drop that sentence** (4.3 step 2 track B, repairs 1 to 5; pinned by `FirmwareSendFailureTests`). Completion is still verified via discovery polling (`WatchFirmwareUpdateAsync`), never via the task. (The same unchecked-read pattern still exists in 4.2.x for waveform/turf/database import — not on the firmware path, left as vendor-stock.)
7. **Do NOT carry diagnostic patches forward**: the R5 diagnostic (`Vita/MmcssPipelineScheduler.cs` redirecting `Instance` to `TaskScheduler.Default`) was a silent-discovery experiment that disables MMCSS real-time audio scheduling. It must be vendor-stock in anything shipped. The R6 discovery-cascade + instrumentation in `Discovery.cs` IS kept (Debug.WriteLine compiles out of Release).
8. **Version-stamp the new drop (added 2026-08-16)**: In `FlexLib_API/FlexLib/FlexLib.csproj`, update `<Version>` and `<InformationalVersion>` to the new vendor version (e.g. `4.2.20.41343`). The About page, crash reports, and debug bundles all report FlexLib's version by querying the built DLL at runtime — the stamp is what makes that query honest. The csproj sat at `0.0.0.0` from the SDK-style conversion until 2026-08-16, so every FlexLib.dll built in between claims no version at all. If the stamp is ever forgotten, the About page will loudly report the missing stamp rather than a version. Stamped `4.3.19.42208` at the 4.3.19 upgrade (2026-12-21).
9. **VitaSocket UDP resilience patch (added 2026-08-05)**: In `FlexLib_API/Vita/VitaSocket.cs`, keep four JJFlex patches (all comment-marked): (a) the `SIO_UDP_CONNRESET` ioctl in the base constructor — suppresses Windows' behavior of throwing `SocketException(ConnectionReset)` on the next Send/Receive after an ICMP port-unreachable echo; (b) send methods (`SendUdp`/`SendUdpAsync`) log-and-continue instead of `Dispose()` on exception, and early-return when `_radioEndpoint` is null; (c) `ReceiveLoop` treats `ConnectionReset` as a non-event and only disposes after 50 consecutive receive failures; (d) the static `TraceSink` hook. Vendor 4.2.x stock code called `Dispose()` from ALL of these catch sites, so a single ICMP bounce during the WAN hole-punch race silently killed the entire UDP data plane (no audio, no meters, `PersistenceLoaded` never set, `start_call` timeout ~34-54s — the 2026-08-05 field-test signature). Companion edits: `FlexLib/Radio.cs` `UdpRegistrationLoop` traces loop start + first success through `VitaSocket.TraceSink` (JJFlex-patch-marked); `Radios/FlexBase.cs` constructor wires `TraceSink` to `Tracing.TraceLine`. Reportable upstream to Flex. Remove (a)-(c) if a FlexLib release ships its own fix; keep the TraceSink wiring regardless.

10. **Package version bumps inside the vendor tree (added 2026-08-17)**: the
    dependency-currency pass raised four NuGet references that live in
    `FlexLib_API` csproj files, so a fresh vendor drop will revert them to
    whatever Flex shipped. Re-apply: `Newtonsoft.Json` 13.0.3 → **13.0.4** and
    `AsyncAwaitBestPractices` 9.0.0 → **10.0.0** in `FlexLib/FlexLib.csproj`;
    `QRCoder` and `QRCoder.Xaml` 1.6.0 → **1.8.0** in
    `UiWpfFramework/UiWpfFramework.csproj`; `RestSharp` 112.1.0 → **114.0.0** in
    `Util/Util.csproj`. RestSharp 114's breaking changes do not reach us — its
    only consumer is `Util/BigCommerce.cs`, FlexRadio's store API, which
    implements no `IAuthenticator` and touches no redirect options. **Left
    deliberately unpatched:** the six `NU1510` warnings from
    `System.Collections.Immutable`, `System.ValueTuple`, `System.Text.Json` and
    `System.Runtime.CompilerServices.Unsafe` references in `FlexLib`,
    `UiWpfFramework` and `Util`. The net10.0 shared framework supplies all four,
    so the references should be *deleted* rather than bumped — but that is a
    structural edit to vendor files for warning hygiene alone, and the trade
    wants a decision rather than a drive-by. The equivalent references in our
    own projects were removed on 2026-08-17.
    **Superseded 2026-12-21 by item 36**, which deletes those four references
    and also removes QRCoder, QRCoder.Xaml, RestSharp and Nito.AsyncEx with
    their only users. Of this item's bumps only Newtonsoft.Json and
    AsyncAwaitBestPractices remain to re-apply.
    **At the 4.3.19 upgrade (2026-12-21):** FlexLib 4.3.19 still ships
    Newtonsoft.Json 13.0.3 and AsyncAwaitBestPractices 10.0.0. Re-apply
    Newtonsoft.Json **13.0.4** (unchanged) and AsyncAwaitBestPractices
    **11.0.0** (raised from 10.0.0 by the 2026-12-21 dependency audit), both in
    `FlexLib/FlexLib.csproj`. 4.3.19 also dropped DotNetZip from its own
    project file, which this tree had already done.

11. **Public accessor for the meter list (applied 2026-08-19, Sprint 32 Track
    A)**: in `FlexLib_API/FlexLib/Radio.cs`, next to `FindMeterByName`, keep the
    comment-marked `public ImmutableList<Meter> GetMeters()` — `lock (_meters)`,
    `return _meters.ToImmutableList()`. `Radio` keeps its meter inventory in
    `private List<Meter> _meters`, guarded throughout by `lock (_meters)`, and
    every accessor around it is public (`FindMeterByName`,
    `FindMetersByAmplifier`, `FindMetersByTuner`) — but there was no way to
    enumerate it, so "what meters does this radio actually have?" was
    unanswerable through the supported API. That is not academic: on 2026-08-16
    a FLEX-8600 reported **102 meters** against the eight the Live Meters tab
    hardcoded, and anything that lets an operator choose which meters to watch
    has to ask the radio rather than carry a list. The patch mirrors
    `FindMetersByAmplifier` exactly — same lock, same `ImmutableList<Meter>`
    return — so it is stylistically vendor-native and cannot hand out a list
    that mutates underneath a caller. It is **purely additive**: no existing
    vendor line changes, so a 3-way merge on the next upgrade cannot conflict
    with it, but it WILL need re-adding if a merge takes `Radio.cs` wholesale,
    which is the whole reason this list exists. `Radios/FlexBase.cs` and
    `Radios/MeterInventory.cs` both depend on it, so a lost reapply is a build
    break rather than a silent degradation — deliberately. **Reportable
    upstream to Flex:** an enumerator for a list whose every other accessor is
    public is an obvious gap, and they may simply add it. History: reviewed and
    written down on 2026-08-16 under a heading reading "Not yet applied",
    because that session needed only a trace and got it by reflection; applied
    on 2026-08-19 when the meter inventory service needed a supported route.
    The reflection in `FlexBase.traceMeterInventory` was deleted in the same
    commit — two ways to reach one private field is how one of them rots
    unnoticed.

12. **Explicit compression on the remote TX audio stream (applied 2026-08-20,
    Sprint 33 Track G)**: two comment-marked patches, both additive.

    In `FlexLib_API/FlexLib/Radio.cs`, keep
    `RequestRemoteAudioTXStream(bool isCompressed)` — sending
    `stream create type=remote_audio_tx compression=opus` or `compression=none`
    — and the `[Obsolete]` attribute on the parameterless original. Vendor stock
    deprecated the parameterless RX request in favour of
    `RequestRXRemoteAudioStream(bool isCompressed)` and never did the same for
    TX, so a client encoding Opus for transmit had no supported way to say so
    and sent Opus into a stream whose compression it never declared. The wire
    format accepts the argument on both directions — FlexLib's own protocol
    comment on the `stream` status parser reads
    `type=<remote_audio_rx|remote_audio_tx> compression=<none|opus>` — and
    `TXRemoteAudioStream.StatusUpdate` already parses the `compression=` key the
    radio answers with. Only the request omitted it. The overload mirrors the RX
    shape deliberately, `[Obsolete]` wording included, so the file carries one
    idiom rather than two.

    In `FlexLib_API/FlexLib/TXRemoteAudioStream.cs`, keep the
    `CompressionSetting` and `LastStatusLine` properties and the one-line
    assignments that fill them. `IsCompressed` is a bool and therefore cannot
    tell `compression=none` apart from a status line carrying no compression key
    at all; both leave it false. Keeping the radio's unparsed answer is what
    makes "what does this radio do with a stream that does not declare
    compression?" an observation rather than an inference. `Radios/FlexBase.RemoteAudio.cs`
    logs both in `opusInputStreamAddedHandler` and raises an error-level line if
    the radio opened the stream as anything other than opus, because every
    packet we send is Opus and a mismatch would be silent transmit with no other
    symptom.

    **This is hygiene, not a bug fix, and the distinction matters if you are
    reading this while chasing dead transmit audio.** A FLEX-8600 answers a
    create sent *without* the argument with `compression=OPUS`, and shipping
    SmartSDR sends the same bare command — both wire-observed on 2026-08-10.
    Declaring compression is not expected to change behaviour on that radio. The
    value is in not depending on an undocumented radio-side default, and in the
    next client author not falling into the same trap. **Reportable upstream to
    Flex:** an API that offers explicit compression on RX and silently defaults
    it on TX is an asymmetry worth closing. Worth reporting in the same breath:
    `RXRemoteAudioStream` compares the compression value case-sensitively
    against `"OPUS"` while `TXRemoteAudioStream` lowercases first, so the two
    directions disagree about what a valid answer looks like. Nothing inside
    FlexLib consumes either `IsCompressed`, and `FlexBase` force-sets the RX one
    to true, which is why that has never bitten.

13. **Instance-scoped radio-list event on WanServer (applied 2026-08-26, Sprint
    35 Track K)**: In `FlexLib_API/FlexLib/WanServer.cs`, keep the additive,
    comment-marked instance event `RadioListReceivedForThisConnection` (plus its
    private raiser), fired at the end of `ParseRadioListMessage` right after the
    stock static `OnWanRadioListReceived` call. Stock FlexLib's
    `WanRadioRadioListRecieved` (sic) event is `static`, so with more than one
    live `WanServer` — one SmartLink session held open per saved account, the
    #259 presence model — every subscriber hears every account's radio list
    with no way to tell whose it is, and a ghost-sweep keyed to the wrong
    account would delete another account's rows. The instance event is what
    `Radios/SmartLink/WanServerAdapter.cs` subscribes (on its own wrapped
    instance); nothing subscribes the static event anymore in our code, but it
    still fires exactly as stock for any consumer that does. Purely additive —
    no vendor line is modified, so a 3-way merge on the next upgrade cannot
    conflict. **Reportable upstream to Flex:** a static event on a
    per-connection class prevents any client from running more than one
    SmartLink session; SmartSDR never does, which is presumably why it survives.

14. **Command producer identity contract (2026-09-26)**: retain the JJFlex patch in
    `FlexLib_API/FlexLib/CommandConnection.cs` and the additions to
    `FlexLib_API/FlexLib/Interface/ICommandCommunication.cs`. Each transport attempt
    owns an immutable `CommandConnection` identity. Connection and data reports carry
    it; the qualified `Connect` overload also returns that exact identity, so a returning
    caller never infers which attempt succeeded by reading the adapter's current field. The common gate covers selection, dispatch and Radio teardown, without holding
    a lock across connection establishment or waiting for a reader. Legacy events remain
    available; Radio consumes the qualified events. `ProducerIdentityTests` guards this
    contract and every patch site listed in items 14 through 18.

15. **TLS producer ownership (2026-09-26)**: keep the JJFlex patch in
    `FlexLib_API/FlexLib/TlsCommandCommunication.cs`. Callbacks capture their own client
    and connection; completion cancels only that client, and delivery rejects a stale
    connection. Message callbacks have the same identity check as disconnect callbacks.
    In `FlexLib_API/FlexLib/SslClientTls12.cs`, keep the JJFlex patches that link
    connection/handshake cancellation to the client, create the writer before completing
    connect, settle failed waiters, and report termination from finally.
    Keep the TLS wrapper from item 2. The old-client-completes-after-reconnect regression
    begins at the wrapper's real `IsConnected` setter, without a socket.

16. **TCP producer ownership (2026-09-26)**: keep the JJFlex patch in
    `FlexLib_API/FlexLib/TcpCommandCommunication.cs`. The endpoint, cancellation source,
    completion source and writer belong to one attempt. Reader completion and asynchronous
    write failure act on that attempt, never on the adapter's replacement fields. The
    read loop terminates once, rather than running a second loop after declaring loss.
    Establish the writer before publishing success. Cancelled or failed attempts complete
    their own waiter, and late cleanup cannot clear a successor's writer or cancellation.

17. **Radio connection reuse (2026-09-26)**: keep the JJFlex patches in
    `FlexLib_API/FlexLib/Radio.cs`: permanent qualified transport subscriptions in the
    constructor, the qualified connection/data handlers, `CommandConnectionChanged`,
    `CurrentCommandConnection`, and the recursion-guarded disconnect under the transport
    gate. Disconnect no longer removes the listener, so every reuse still reports loss.
    Handshake commands and post-connect initialization verify and hold the identity
    returned by the qualified Connect overload.
    Never restore a subscription-only fix: it leaves stale producer cancellation intact.

18. **Radio client evidence (2026-09-26)**: keep the JJFlex patches in
    `FlexLib_API/FlexLib/Radio.cs` that carry the parser's connection into `ClientReported`.
    `ParseHandle` reports the own handle; `ParseClientStatus` reports immutable connected
    values before shared object mutation, and a departure before any collection lookup or
    forced-disconnect callback. Discovery/list updates never emit these reports. A real
    departure must still arrive when discovery already removed the client. Preserve the
    collection-omission regression in `ProducerIdentityTests` when upgrading.

19. **IQ packet evidence (2026-10-19)**: keep the comment-marked instance event
    `RXAudioStream.IFPacketReady` and its call in `AddRXData(VitaIFDataPacket)`.
    It passes the borrowed packet, including timestamps, packet count, class and
    samples, synchronously before the existing `DataReady` call. Both the packet
    object and its payload are reused: subscribers must copy inside the handler.
    The Opus overload and the existing `DataReady` signature are unchanged.
    The IQ recorder needs these fields to establish gaps and validate every
    packet against the echoed rate. RXAudioStream.cs is no longer safe to copy
    from a vendor drop without merging this patch.

20. **Slice recorder duration (2026-10-24)**: keep the comment-marked JJFlex patch
    in `FlexLib_API/FlexLib/Slice.cs` that exposes the radio's `record_time`
    status as the read-only `RecordTimeRaw` property and raises `PropertyChanged`
    only when the raw value changes. The recorder parses this field to recover a
    take's length after reconnect and logs the raw value for bench validation
    without enabling telnet tracing. Remove this patch if a later FlexLib release
    exposes the same radio-reported field.
    **Stock FlexLib lists `case "dax_clients":` and `case "record_time":` as
    stacked, empty labels.** When re-applying, give `dax_clients` its own
    comment-marked `break;` BEFORE putting the body under `record_time`.
    Until 2026-11-07 the body sat directly under both labels, so C# fell through
    and any slice status carrying `dax_clients=N` was stored as a record time of
    N seconds. `Radios.Tests/SliceDaxClientsStatusTests` pins the break in the
    source and in behaviour.

21. **Command write-time gate (2026-11-05, ruled by Noel 23:49)**: keep the
    comment-marked JJFlex patches ("write-time gate (MIGRATION.md item 21)") in
    `FlexLib_API/FlexLib/CommandConnection.cs` (the `CommandWritePin` class, and
    `CommandCommunicationBase.AdmitWrite`), in `TcpCommandCommunication.Write`,
    `TcpCommandCommunication.WriteAsync` and `TlsCommandCommunication.Write` (each calls `AdmitWrite` with the
    connection of the attempt or session it is about to write through), and in
    `Radio.SendCommand` (its not-connected early return tells a pinned caller).
    - **What it is.** A caller pins its command writes, on its own thread, to the
      `CommandConnection` it checked, with an optional predicate. A pinned write
      is admitted only to that connection, still Connected, and only if the
      predicate still holds AT the write. The predicate is asked under the
      transport's `ConnectionSync`, the gate the reader dispatches every report
      under, so a report already dispatched is seen; the bytes go out after the
      gate is released (no lock is held across I/O). A predicate that cannot get
      the gate within `CommandWritePin.SerializeBound` (100 ms) fails closed,
      EXCEPT an unkey of the caller's own carrier (`sendWhenUnconfirmed`, added
      2026-11-06 after Codex's #596 B11): it then asks its predicate without the
      gate and is refused only by a positive answer or a connection that is not the
      pinned one, never by contention. A refused write is not written, and the pin
      records and reports why. `TcpCommandCommunication.WriteAsync` is covered too
      (decided before its first await).
      Unpinned writes (the emergency kill, every ordinary command) are untouched.
    - **Why.** The check-to-write interval: the app checked its radio, connection,
      ownership, receive and mic selection, then FlexLib's setter wrote through
      whatever attempt was current when it actually wrote. Codex's fifth
      re-checks of the 2026-11-02 junk box batch reproduced it: a writer paused
      past the app's one-second drain at `SendCommand`'s pre-write point wrote
      xmit 0, vox_enable=1 and mic input MIC onto a connected replacement (#596
      B9, #861 N1, also with the real TCP adapter and a memory stream), and a
      foreign client's carrier, a reported transmit or a newer mic choice
      arriving after the check was never seen (#596 B10, #861 N3). The app's
      callers are in `Radios/FlexBase.PinnedWrites.cs` (`StepOnPinnedTarget`).
    - **Re-apply after an upgrade.** Merge, never blind-copy, the four files.
      `CommandWritePin` and `AdmitWrite` are additions. Each adapter's `Write`
      must call `AdmitWrite` with the connection of the exact attempt or session
      it then writes through, before it writes. `RepairFiveTransmitTests.
      The_write_time_gate_is_still_patched_into_the_vendor_transport` pins all
      six sites and this entry; the boundary schedules in that class are its
      behavioural tests.
    - **When it could be removed.** If FlexLib ever offers a connection-bound,
      conditional command write (write this on that connection only if a
      condition holds when it is written), or if every app write moves to its
      own per-connection writer.

22. **Forced writes for our unkeys and restores (2026-11-06, Noel 23:54: "fixing
    flexlib fixes the app")**: keep the comment-marked JJFlex patch in
    `FlexLib_API/FlexLib/Radio.cs` beside the `Mox` property:
    `SendCommandForced`, `SendMoxOff`, `SendTuneOff` and `SendMicInput`.
    - **What it is.** Each always issues its command (`xmit 0`, `transmit tune 0`,
      `mic input X`), whatever FlexLib's cache reads, and changes the cache (and
      raises its property) only once the transport has really admitted the write:
      a `CommandWritePin` (item 21) can refuse it, and then the cache is left as the
      radio last reported it. Each returns whether the command went out.
    - **Why.** The vendor setters skip a value equal to their cache, and cache it
      BEFORE they send. Codex's seventh re-checks of the 2026-11-02 junk box batch
      (#596 B13 and B14, #861 B1) delivered a real RECEIVE or `tune=0` report
      while our ON was being written: the cache read OFF, so the send's release, the
      teardown's own unkey, the tune OFF and the emergency tune drop sent nothing,
      and the app believed its OFF had gone. A refused setter also left an unsent
      value in the cache (round 7's F4/T2), which the app had to guess its way back
      from.
    - **The app's callers:** every own-carrier unkey, tune OFF and the emergency
      kill (`FlexBase.TransmitAdmitted`, `UnkeyOwnCarrier`, `EnqueueTuneWrite`, the
      `Transmit` setter's OFF), and the direct mic put-back (`PutBackNow`).
      `RepairFiveTransmitTests.The_forced_writes_are_still_patched_into_the_vendor_radio`
      pins the four members and this entry.
    - **Re-apply after an upgrade.** Merge, never blind-copy, `Radio.cs`. The
      members are additions; they use the private `_mox`, `_txTune`, `_micInput`
      and `SendCommand` and must be updated if those are renamed.
    - **A write counts only when its writer returned (2026-11-06, Codex's #596
      B15).** `CommandWritePin.Written` is counted by each adapter AFTER its writer,
      through `CommandCommunicationBase.ReportWrite`; admission is `Admitted`. A
      missing writer or a writer that throws refuses the pin. So keep, as JJFlex
      patches marked "item 22": `ReportWrite` and `CommandWritePin.Delivered` and
      `Admitted` in `CommandConnection.cs`; the outcome reporting in
      `TcpCommandCommunication.Write`, `.WriteAsync` and `TlsCommandCommunication.Write`;
      `SslClientTls12.TryWrite` (its `Write` now calls it); and
      `SendCommandForced`'s own pin for an unpinned caller. Otherwise a dropped OFF
      reads as sent, the app retires its outstanding key, and a later kill sends
      nothing.
    - **A forced write's cache update loses to a newer report (2026-11-06, Codex's
      #861 B3).** `SendCommandForced` notes how many reports of its property the
      parser has made before it writes, and changes the cache after the write only
      if none came meanwhile. Each count is taken with the cache write it belongs
      to, under `_reportedCacheSync`: `_moxReports` in the `InterlockState` setter
      (only a report that updates this client's Mox), `_txTuneReports` at the
      transmit status's `tune`, `_micInputReports` at its `mic_selection`. Keep
      those three parser edits with the helper, marked "item 22".
    - **A pinned write says when it was written (2026-11-06, Codex's #863 F2).**
      `CommandWritePin.OnWritten` is called from `Delivered` the moment the writer
      returned without an exception, on the writing thread, before the caller
      resumes. The app marks its own unkey there, so the radio's first receive
      report after the bytes left is never dated before them. Keep it with
      `Delivered`, marked "item 22".
    - **The app reads FlexLib's privates by reflection here (recorded
      2026-12-18, repair round fourteen).** `Radios/FlexBase.MoxPutBack.cs` reads
      `_moxReports`, `_reportedCacheSync`, `_mox`, `_interlockState` and
      `_txClientHandle` from `Radio`; `MoxPutBackTests` fails if any is renamed.
      Since item 35 the `Mox` setter puts back its own refused value itself, so
      the put-back mostly finds nothing to do, and raises nothing when it does
      nothing.
    - **When it could be removed.** If FlexLib's setters stop skipping equal values
      for commands, or offer an always-send variant.

23. **Slice frequency report arrival (2026-11-06)**: keep the comment-marked
    JJFlex patch in `FlexLib_API/FlexLib/Slice.cs`: the public event
    `FrequencyReported(Slice, double, bool changed)` (declared beside `_freq`),
    its raiser `OnFrequencyReported`, which calls each subscriber in its own
    try/catch so a throwing subscriber cannot stop the others or the Freq
    notification (added 2026-11-06, repair round 10), and its two raises in
    `StatusUpdate`'s `rf_frequency` case, one before the equal-value `continue`
    and one just before the changed value's `RaisePropertyChanged("Freq")`
    (after `_freq` holds it, so a throwing Freq subscriber cannot hide it). Stock
    FlexLib raises nothing for a frequency status equal to its cached value, so
    the app could not tell that the radio had reported at all; the tuning guard
    needs every report's ARRIVAL to know the radio has answered a tune (#642).
    The Freq notification is unchanged. Pinned by
    `TuningReceiptTests.The_FlexLib_frequency_report_patch_is_marked_and_in_place`
    and the behaviour test beside it. (Numbered 23 at the merge of 2026-11-06: items 21 and 22 were
    added on the batch branch the same week.)

24. **Identity from a radio list, never a command (2026-11-06)**: keep the
    comment-marked JJFlex patch in `FlexLib_API/FlexLib/Radio.cs`, the public
    `UpdateIdentityFromList(nickname, callsign)` beside the `Nickname` setter.
    The stock `Nickname` and `Callsign` setters send `radio name` and
    `radio callsign`, which the radio keeps in firmware, and FlexLib's
    `SendCommand` asks only whether the TRANSPORT is up. `FlexBase`'s SmartLink
    list merge (`UpdateRadioDiscoveryFields`) used those setters, so a list that
    lagged a rename could write the old name back into somebody's radio. The
    merge now leaves a connected radio's identity to the radio's own status and
    updates any other copy through this method, which sets the fields, raises
    `PropertyChanged`, and sends nothing. **The vendor's own LAN discovery
    refresh had the same defect and is patched the same way** (repair round 1,
    2026-11-06): `FlexLib_API/FlexLib/API.cs` `RefreshRadio`, which runs on every
    discovery packet for a radio already in the list, used the sending setters
    in both of its branches; both now leave a connected radio's identity to its
    status and otherwise call `UpdateIdentityFromList`, comment-marked
    `JJFlex patch`. `Discovery.cs` and `WanServer.cs` still use the setters, but
    only on a `Radio` they have just constructed, before the new object is
    published or connected (it has its own disconnected adapter, which sends
    nothing), so nothing can be sent there; re-check that when merging a new
    drop. **Repair round 2 (2026-11-06) makes the copy atomic against the
    radio's own word.** `UpdateIdentityFromList` refuses while the radio is
    flagged connected or its command transport is up, and does its check and
    both writes under a private `_identityGate`, raising its notifications only
    after; the radio's identity reports (`ParseRadioStatus` callsign and
    nickname, `UpdateInfo` callsign and name) and the `Connected` setter take
    the same gate. Without it a copy could write the name, a connect and the
    radio's own report could land during its notification, and the copy then
    wrote the stale callsign over the report. **Repair round 3 (2026-11-06)
    patches the two sending setters themselves.** `Callsign` and `Nickname`
    assigned the sanitized value to the shared field and then built the command
    by reading that field AGAIN, so a report received in between was put on the
    wire as if the operator had typed it. Each now does its check and write
    under the same gate and builds the command from its own sanitized value;
    the command and the notification go out after the gate is released. The
    setters also carry a test seam, `AfterIdentityCached`, null in the product,
    invoked between the write and the command. Keep all eight gated sites on a
    new drop: the list copy, the two parser cases in `ParseRadioStatus`, the two
    in `UpdateInfo`, the `Connected` setter, and both setters. Pinned by
    `Radios.Tests/DiscoveryMergeWritesTests` and `Radios.Tests/IdentityGateTests`
    (a contention row per site, the wire argument under a landed report, and a
    source pin that nothing is raised or sent inside the gate). Numbered 24
    because the 2026-11-02 junk box carries items 21 (the write-time gate), 22
    (forced writes) and 23 (slice frequency report arrival), and its tests pin
    its 23 literally; this entry and every comment citing it were renumbered
    from 23 before the two batches merged. Keep it until a FlexLib release
    offers a non-sending way to update a radio's identity.

25. **Command write order (2026-11-06, the 2026-11-02 junk box batch; Codex's
    #596 B4)**: keep the comment-marked JJFlex patches ("write order (MIGRATION.md
    item 25)") in `FlexLib_API/FlexLib/CommandConnection.cs` (`CommandWritePin.AtTheBytes`
    and the `atTheBytes` parameter of `CommandWritePin.Pin`; in
    `CommandCommunicationBase`, the `_writeGate` (a `CommandWriteGate`) with
    `EnterWriteGate`, `EnterWriteGateAsync`, `ExitWriteGate`, `AdmitAtTheBytes` and
    `ReportRefusal`; the `CommandWriteGate` class; and `CommandWritePin.UrgentWrites`
    with `UrgentNow`), in `TcpCommandCommunication.Write` and `.WriteAsync`, in
    `TlsCommandCommunication.Write`, and in `Radio.cs` the `urgent` parameter of
    `SendCommandForced`, which `SendMoxOff` and `SendTuneOff` set. (Numbered 25
    because the other junk box batch holds 24.)
    - **What it is.** One write at a time per adapter. Each `Write`/`WriteAsync`,
      after item 21's `AdmitWrite` (whose question waits for the dispatch gate,
      outside this one), takes the write gate, asks the pin's `AtTheBytes`
      question, hands its one line to the writer, and lets the gate go; the pin is
      told the refusal or the outcome after that. Every write takes it, pinned or
      not, the emergency kill's OFF included (a `StreamWriter` is not safe for two
      writers anyway).
    - **What holds it, and for how long.** One write: its in-memory `AtTheBytes`
      question and the hand-off of one line to the stream (AutoFlush, so the
      socket send, which returns once the kernel has buffered it). Never the
      dispatch gate's wait, and nothing else is taken under it, except the one
      no-wait try of reports held at the bytes (below). Callers' setters only
      queue and never take it.
    - **Who goes next (corrected 2026-11-06, Codex's R2 on the rulings round).**
      This entry first said every write, the kill included, waits for at most one
      line. With a plain semaphore that was false: an OFF queued behind ordinary
      waiters (measured: the line in progress, then `mic input BAL`, then
      `xmit 0`). Now a forced OFF (`SendMoxOff`, `SendTuneOff`, marked with
      `CommandWritePin.UrgentWrites`) goes before every ordinary waiter, so **an
      OFF waits for at most the line in progress when it arrives, plus any other
      OFF already waiting**. Ordinary writes wait behind waiting OFFs and get no
      such bound. The OFF still takes the gate (never exempt: that would put two
      writers into one StreamWriter and reopen B4). An OFF queued on the command
      loop waits for the loop as before; this gate adds at most one line to that.
      Only a stalled link makes the line in progress long, and then nothing can go
      out on that connection anyway.
      An urgent writer on the async path (`WriteAsync`, through
      `CommandWriteGate.EnterAsync`) is registered synchronously, on the caller's
      thread, before its wait is handed to the thread pool (2026-11-06, Codex's F2),
      so a busy pool cannot let an ordinary writer in ahead of it. Today's forced
      OFFs use the synchronous path.
    - **Why.** Two LOCAL writes overtook each other: an immediate VOX or CW
      break-in restore was admitted, then preempted before its writer; the
      operator's OFF was queued and written by the command loop meanwhile; then the
      restore's ON went out. Wire OFF, OFF, ON, cache OFF, nothing owed. Not the
      accepted interval of a radio change not yet received: no report is involved.
      The operator's choice is recorded before his write is queued, and his write
      waits for this gate, so a restore either writes first (and his OFF follows
      it) or sees his choice at the bytes and refuses.
    - **The app's callers:** `FlexBase.StepOnPinnedTarget`'s `atTheBytes`, passed by
      the VOX owner's restore (`VoxPauseOwner`'s operator question) and by both mic
      put-backs (`PutBackNow`, `WriteSwitchBackPutBack`'s raw send). Restores made ON
      the command loop are already ordered with the operator's queued writes by the
      loop itself.
    - **Pinned by** `TransportWriteOrderTests` (Codex's schedule on the real TCP
      adapter, its opposite-order control, the at-the-bytes refusal, the forced
      OFF's three-thread schedule (R2), the J10 retry against a new run (R1), and
      `The_write_gate_is_still_patched_into_the_vendor_transport`, which also pins
      this entry).
    - **Reports held at the bytes (2026-12-18, #1452 repair round 9).** For ONE
      app caller, a stranded tune key's automatic unkey, the decision and the
      bytes must be one moment for the radio's reports. Inside
      `CommandWritePin.HoldReportsAtTheBytes()` (a thread scope, the nested
      `CommandWritePin.ReportsHold`, with `ReportsHoldNow` and the pin's internal
      `HeldRefusal`), a pinned write: takes `ConnectionSync` in `AdmitWrite`,
      bounded, and keeps it once admitted; in `EnterWriteGate`
      (`HoldReportsForTheBytes`) takes the write gate at once when it is free, or
      else lets `ConnectionSync` go FIRST, waits for the write gate with no
      dispatch gate held, and then only TRIES `ConnectionSync` (no wait); asks
      `AdmitAtTheBytes` and runs its writer under both; and `ExitWriteGate` lets
      both go. A dispatch gate not had, at admission or at the bytes, refuses the
      write (never the unkey's contention fallback) and is recorded as
      `Contention`, so the app may ask again; an asynchronous write in the scope
      is refused (`EnterWriteGateAsync`). **This is the one write that holds the
      reader across its socket hand-off**, one line; nothing ever waits for
      `ConnectionSync` while holding the write gate. Every other write, the
      operator's releases and the emergency kill included, is unchanged. The
      adapters are untouched: all of it is in `CommandConnection.cs`. Pinned by
      `Radios.Tests/StrandedTuneKeyTests` (Codex's busy-writer rows, the split
      reader at the bytes and the paused reader).
    - **Re-apply after an upgrade.** Merge, never blind-copy. Each adapter's write
      must take the gate after `AdmitWrite` and before its writer, ask
      `AdmitAtTheBytes` under it, and report to the pin only after releasing it.
    - **The check key's mark lives inside its question at the bytes (recorded
      2026-12-18, repair round fourteen; done in round eleven).** An Audio Check's
      key is marked admitted inside its own `AtTheBytes` question
      (`FlexBase`'s `claimAtTheBytes`, after `CheckPowerClaim.CommitKeyAtTheBytes`),
      under this gate, so the reports the radio sent while the key waited are
      never read as its carrier. Since item 35 the same key also carries its
      claim as `CommandWriteAuthority`, so the line's admission passes it.
    - **When it could be removed.** If FlexLib serializes its own command writes
      and offers a conditional write asked at the moment of writing.

26. **A tune's success reply is its receipt (2026-11-06, the 2026-11-02 junk box's
    rulings round two, from the 8600 bench)**: keep the comment-marked JJFlex patch
    in `FlexLib_API/FlexLib/Slice.cs`, `Slice.AcceptTuneReply(double mhz)`, declared
    just above `_freq`.
    - **What it is.** It puts the value a tune asked for into FlexLib's slice
      frequency cache and raises the `Freq` notification when the value changes.
      The app calls it from BOTH replies to its own `slice tune` command
      (`FlexBase.TuneReplied`, through `PublishReply`), which run on the reader in
      order with the radio's statuses, so a status the radio sends after the reply
      still overwrites it:
      - a success reply: the value the command asked for;
      - a refusal (non-zero) whose body is a number: that number, the frequency
        the radio KEPT, read as the vendor's own `Slice.SetFreqReply` reads it
        (added 2026-11-06, Codex's B2). A non-numeric body leaves the cache as the
        radio last answered or reported.
      Either is published only when its reply is newer than every reply already
      published for that slice (`FrequencyEchoGuard.NewestReply`).
    - **Why.** Measured on a FLEX-8600 on 2026-11-06 (bench report
      `2026-11-06-junkbox-1102-bench-report.md`, Fail 1): the radio sends a slice's
      new `rf_frequency` to every OTHER client and none to the client that tuned
      it, which gets only `R|0|`. **This is per property, not a rule of the
      radio:** measured again on 2026-11-06 with a raw LAN client
      (`bench-2026-11-06-xmit0/micechoprobe.log`, `muteechoprobe.log`), `radio set
      mute_local_audio_when_remote` likewise gets only its reply, but `mic input`
      IS echoed to its writer, as `transmit ... mic_selection=`, before the reply.
      Never generalise one property's measurement to another. The app tunes through the reply-bearing path
      rather than the `Freq` setter (whose cache write before sending stood in for
      that status), so FlexLib's cache stayed on the OLD frequency until another
      client connected, and every reader that asks the slice (F, the title, the
      transmit notice, `TXFrequencyAsReported`) read the old number.
    - **Item 23 has no consumer since this change.** The app no longer subscribes
      to `Slice.FrequencyReported`: it waited for a report of our own tune that
      never comes. The patch is left in place, harmless; removing it is a separate
      decision.
    - **Pinned by** `TuningReceiptTests.The_FlexLib_tune_reply_patch_is_marked_and_in_place`
      and the reply-only tests beside it.
    - **Re-apply after an upgrade.** Merge `Slice.cs`; the member is an addition
      that uses the private `_freq` and `RaisePropertyChanged`.
    - **When it could be removed.** If the radio starts reporting a tune to the
      client that sent it, or the app goes back to the `Freq` setter.

27. **Transmit filter setters send what they computed (2026-11-06)**: keep the
    two comment-marked JJFlex patches in `FlexLib_API/FlexLib/Radio.cs`, in the
    `TXFilterLow` and `TXFilterHigh` setters. Each works out a clamped edge,
    kept at least 50 Hz from the other edge and inside 0 to 10000 Hz, and stock
    code then passed the UNCLAMPED `value` to `_SetTXFilter`, which stored and
    sent it. So the 50 Hz minimum was never enforced, and a low edge at or
    above the high edge was dropped by `_SetTXFilter`'s own low-below-high
    check, silently, while Home's field, the Audio Workshop and the Radio
    menu's TX filter items said the new value. The patch passes the computed
    `new_cut` instead. FlexLib's own transmit rules are unchanged; no limit
    was added. Pinned by `Radios.Tests/TxFilterWriteReadoutTests` (a gap under
    50 Hz, a low edge above the high, a high edge under the low plus 50, the
    in-rules control, and a source pin on both setters). Numbered 27 because
    the 2026-11-02 junk box carries items 21, 22, 23, 25 and 26 and this batch
    carries 24, so 27 cannot collide when the two batches merge. Remove it if
    a FlexLib release sends the clamped edge itself.

28. **A transmit power value FlexLib cannot parse is logged (2026-11-11)**:
    keep the four comment-marked JJFlex patches in
    `FlexLib_API/FlexLib/Radio.cs`, in `ParseTransmitStatus`'s
    `max_power_level`, `max_internal_pa_power`, `rfpower` and `tunepower`
    cases. Each reads its value with `int.TryParse` and, on a failure, stock
    code wrote only `Debug.WriteLine`, which a Release build compiles out, so
    the installed app dropped a fractional reading with no trace at all. The
    patch writes the same line with `Trace.WriteLine` instead. FlexLib defines
    TRACE in both configurations (the SDK default; the project sets no
    constants), and `Trace` output goes through `Trace.Listeners`, where
    `JJTrace`'s `TraceRouterListener` hands it to the diagnostic log whenever
    a log session is running. A Debug build already got these lines: .NET
    gives `Debug` output to the same listeners (shown with a listener on the
    unpatched code before the patch). Parsing is unchanged: the three fields
    that skip a bad value still keep the previous one, and `max_power_level`
    still carries on with zero, as stock code does. **Scope, deliberately:**
    these four fields only, out of about three hundred `Debug.WriteLine`
    discards in `Radio.cs`; a vendor patch stays minimal. Every occurrence is
    logged. Pinned by `Radios.Tests/TransmitStatusDiscardTraceTests` (a
    source pin on the four case blocks, this entry, and the lines reaching
    `Trace.Listeners` with parsing unchanged). Remove it if a FlexLib release
    logs these through `Trace` itself or parses the power family as a
    fraction.

29. **Both advertised port pairs (2026-11-19, the SmartLink connection tiers
    work)**: keep the new file `FlexLib_API/FlexLib/AdvertisedPorts.cs`, the
    comment-marked `AdvertisedPorts` property on `Radio` (in
    `FlexLib_API/FlexLib/Radio.cs`, beside `NegotiatedHolePunchPort`), and the
    comment-marked `AdvertisedPorts = new AdvertisedPorts(...)` member at the
    end of the radio initializer in `WanServer.ParseRadioListMessage`. Stock
    reads the manual pair (`public_tls_port`, `public_udp_port`) and the UPnP
    pair (`public_upnp_tls_port`, `public_upnp_udp_port`) and keeps only one
    in `PublicTlsPort`/`PublicUdpPort`, so a dead manual pair hid a working
    UPnP pair from everything downstream. The patch keeps both, each by
    source, with `upnp_supported` and the hole-punch flag exactly as the
    parse computed it, in an immutable record nothing on the connect path
    writes. An absent field, or one that is not a whole number, is -1 there
    (stock's `int.TryParse` turns a malformed one into 0, which stock then
    treats as a port); deciding that a pair is usable, both ports from 1 to
    65535, is JJ Flexible's policy, not FlexLib's. The UPnP ports are read
    whether or not `upnp_supported` is 1, and the flag is kept beside them.
    **Stock's own selection is unchanged**: `PublicTlsPort`, `PublicUdpPort`,
    `IsPortForwardOn` and `RequiresHolePunch` are computed exactly as before.
    `Radios/FlexBase.Wan.cs` `UpdateRadioDiscoveryFields` carries the record
    onto the radio object a list refresh updates. Pinned by
    `Radios.Tests/RadioListBothPairsTests`. Remove it only if FlexLib itself
    exposes both pairs by source.

30. **Qualified-UDP observation (2026-11-19, the SmartLink connection tiers
    work; number 29 is that work's radio-list parse patch)**: keep the new
    file `FlexLib_API/FlexLib/QualifiedUdpObservation.cs` (`QualifiedUdpWatch`
    and `QualifiedUdpObservation`) and the comment-marked JJFlex patches in
    `FlexLib_API/FlexLib/Radio.cs`: the `_openStartedTimestamp` stamp at the
    top of `Connect`, `WatchedUdpCallback` passed instead of
    `UdpDataReceivedCallback` at BOTH `VitaSocket` constructions
    (`StartEarlyHolePunch` and `StartUdp`), and the block beside
    `_udpSuccessfulRegistration` (`ObserveUdp`, `QualifiedUdpObserved`,
    `VitaSocketGeneration`, `IsCurrentVitaSocket`). Each VITA socket gets a
    watch before it can receive, and the watch sees every datagram before
    the `_connected` gate in `UdpDataReceivedCallback`, so it starts at socket
    creation. The first Flex VITA packet whose SOURCE ADDRESS is the radio's
    (`IP` when the socket was made; the port may differ, as the source latch
    allows) is traced through `VitaSocket.TraceSink` as a `QualifiedUdp:`
    line (socket generation, matched, source, expected address, ms since the
    socket was created, ms since `Connect` began, whether the open had
    completed, the command connection) and raises `QualifiedUdpObserved` off
    the receive thread. The first Flex VITA packet from any other address is
    traced with `matched=false` and raises nothing. **Purely additive:**
    `_udpSuccessfulRegistration` still flips on any Flex-OUI packet from any
    sender, and no packet is dropped, delayed or reordered. Stock FlexLib
    checks nothing about who sent a VITA packet, which is why a connect
    cannot be proven from its flag or from a byte counter that includes TCP.
    Pinned by `Radios.Tests/QualifiedUdpObservationTests`. Remove it only if
    FlexLib gains its own per-socket, source-checked arrival report.

31. **The Power Genius XL's interlock reason is kept (2026-11-20)**: keep the
    two comment-marked JJFlex patches in `FlexLib_API/FlexLib/Radio.cs`: the
    `PGXL` value appended to the `InterlockReason` enum (after `TGXL`, so no
    existing value moves), and the lines at the end of
    `ParseInterlockReason` that map a reason containing `PG-XL` to it. When
    the Power Genius XL holds off transmit, the radio reports
    `reason=AMP:PG-XL`; stock FlexLib named only the tuner's `AMP:TG`, and
    `ParseInterlockStatus`'s `reason` case deliberately let the PG-XL's
    string through as `None` (its `!value.Contains("PG-XL")` clause, left
    as it was and now unreached for that string). So a refused tune could
    not say the amplifier was the cause. The match is FlexLib's own,
    `Contains("PG-XL")`. Any other amplifier's `AMP:<name>` still hits that
    case's `continue` and leaves the previous reason standing, as stock code
    does; out of scope here. The app reads the value in one place,
    `TuneAnswer.NotKeyedSentence`. Pinned by
    `Radios.Tests/PgxlInterlockReasonTests` (the reason parsed through
    `ParseInterlockStatus`, the tuner's reason as a positive control, the
    enum order, the tune sentence, and a source pin on both markers and this
    entry). Numbered 31 because main ends at 28 and the SmartLink tiers
    branch adds 29 and 30. Remove it if a FlexLib release names the PG-XL's
    reason itself.

32. **An amplifier reason FlexLib does not know clears the old one
    (2026-11-21)**: keep the comment-marked JJFlex patch in
    `FlexLib_API/FlexLib/Radio.cs`, inside `ParseInterlockStatus`'s `reason`
    case, in the block that rejects a reason `ParseInterlockReason` cannot
    name. Stock code wrote a debug line and `continue`d, so
    `InterlockReason` kept whatever it held before: an `AMP:KZX-2500` after
    an `OUT_OF_BAND` left `OUT_OF_BAND` standing, and a tune that amplifier
    refused was explained as out of band. Now, when the rejected value
    starts with `AMP:` (ordinal), the case stores `None` instead of
    skipping, and the tune answer falls to its general refusal. The debug
    line is kept. This replaces item 31's remark that any other amplifier
    still hits the `continue`. **Scope, deliberately:** only an `AMP:`
    value, not every unknown reason; any other unrecognised reason is still
    skipped as stock code does. It also clears on a bare `AMP:` and on any
    `AMP:` value other than the two already named (`AMP:TG`, FlexLib's,
    and the PG-XL's, item 31). Whether any amplifier other than 4O3A's
    sends `AMP:` is not established, so this may rarely fire. Pinned by
    `Radios.Tests/PgxlInterlockReasonTests` (an unknown amplifier after
    `OUT_OF_BAND` reads `None`, a bare `AMP:` likewise, an unknown
    non-amplifier reason still leaves the old one, and a source pin on the
    marker and this entry). Numbered 32 because 29 and 30 are the SmartLink
    tiers branch's. Remove it if a FlexLib release clears or names an
    unknown amplifier's reason itself.

33. **Qualified-UDP observation, once per socket AND command connection
    (2026-11-20, the SmartLink connection tiers work, the attempt walk)**:
    in `FlexLib_API/FlexLib/QualifiedUdpObservation.cs`, keep
    `QualifiedUdpWatch`'s `_matchedUnder` field and the three lines of
    `Observe` that use it, and the two reworded comments beside
    `QualifiedUdpObserved` in `FlexLib_API/FlexLib/Radio.cs`. Item 30 raised
    a matched observation once per VITA socket. On a hole punch the socket is
    made (`StartEarlyHolePunch`) BEFORE the command connection that will own
    it, so the first packet from the radio's address can arrive under the
    PREVIOUS command connection, or none: for example the tail of an earlier
    session's stream reaching the same fixed punch port. The connect proof
    rightly refuses a sighting that did not arrive under its own attempt's
    command connection; with one sighting per socket, refusing that one meant
    the socket could never prove itself, and a working connection would have
    been torn down as unproven. The watch now reports the first matched packet
    under EACH command connection (compared by reference; no connection yet
    counts as one more case), so a later packet under the right connection is
    still seen. A packet under the same connection as the last sighting costs
    the receive thread one reference comparison and is not reported again.
    Nothing else changes: unmatched addresses are still traced once per
    socket, `_udpSuccessfulRegistration` is untouched, and no packet is
    dropped, delayed or reordered. Pinned by
    `QualifiedUdpObservationTests.A_later_packet_under_another_command_connection_is_a_new_sighting`
    and its neighbours. **Numbering:** it was 31 on the tiers branches and
    became 33 at the merge (2026-11-24), because main's PG-XL item already held
    31; `sprint49/integration`'s own 21 takes the next free number, 34.

34. **Slice noise levels in status (2026-11-11, Sprint 49 Track E follow-up,
    #1012)**: keep the three comment-marked cases in `Slice.StatusUpdate` in
    `FlexLib_API/FlexLib/Slice.cs`: `nrl_level`, `anfl_level` and `nrs_level`.
    The radio sets Legacy NR's level with `lms_nr_level`, Legacy Auto-Notch's
    with `lms_anf_level` and Spectral NR's with `speex_nr_level`, and reports
    them back in ordinary slice status under the shorter keys (read from a
    FLEX-8600 on 2026-11-08). Stock FlexLib has no case for the reported keys,
    so they fell to "Key not parsed" and its cache held only what this client
    last wrote. Each case does exactly what the neighbouring `nr_level` and
    `anf_level` cases do: parse 0 to 100, set the private field (`_nrl_level`,
    `_anfl_level`, `_nrs_level`) and raise `PropertyChanged` for `NRL_Level`,
    `ANFL_Level` or `NRSLevel`. **They must never assign the public properties:
    those setters send `slice set` to the radio, so every status line would
    write back.** NR Filter's level (`nrf_level`) is not reported (an 8600
    answers it "Bad field") and gets no case. Ruled by Noel 2026-11-09 15:42
    (S5, "yes") as an exception to "never edit vendored FlexLib" for these
    three cases only. With them, JJ Flexible follows the radio for those three
    levels instead of holding a saved intent (ruled 2026-11-11 20:30, S12).
    Purely additive: no vendor line changes, so a 3-way merge cannot conflict,
    but a wholesale copy of `Slice.cs` drops them silently and the three levels
    read 0 again. `Radios.Tests` `SliceNoiseLevelStatusTests` fails if they go.
    Remove if a later FlexLib release parses these keys itself.
    **RETIRED at the 4.3.19 upgrade (2026-12-21): FlexLib 4.3.19 parses all
    three itself**, in `Slice.StatusUpdate` cases of its own with the same keys,
    the same private fields and the same property notices, and never through the
    public setters. The three-way merge conflicted on exactly these five blocks
    (two of the vendor's cases sit where ours did), and every one was resolved
    to the vendor's code, so no JJFlex patch is left here. Two differences from
    our cases, both read from the vendor source: the vendor accepts any whole
    number rather than 0 to 100 (the noise surfaces clamp what they read to the
    level's range), and FlexLib 4.3.19 removed NR Filter's level outright, so
    there is still no `nrf_level` case. `SliceNoiseLevelStatusTests` now pins the
    vendor's own cases; it fails if FlexLib ever drops them again.

35. **One admission at the bytes for every command line (2026-12-18, Sprint 49
    repair round fourteen, #1444, the S4 ruling, Route A)**. Ruled by Noel
    2026-12-18: *"yes A, and it wouldn't be the only time we've fixed flexlib.
    When we integrate flexlib new versions, we'll check all of our changes and
    make sure that it all works/codex is also happy."* The approval covers
    three things and nothing else: the admission at the bytes, its outcome
    plumbing, and the optimistic setters' outcome. Repair round fifteen added
    two more under the same ruling: one grammar for stop and start, and each
    send's outcome scoped to that send. Repair round seventeen added one more:
    FlexLib marks a slice's and a transverter's lifetime boundary itself (see
    "The lifetime boundary" below). Repair round eighteen added one more:
    FlexLib records which of a slice's safety fields the radio has positively
    reported (see "Positive evidence" below). Every line is comment-marked "JJFlex
    patch (MIGRATION.md item 35)". Numbered 35 because 34 was the last item on
    this branch.
    - **What it is.** Every command line FlexLib writes through its TCP or TLS
      adapter is asked ONE question under the adapter's write gate (item 25),
      immediately after the pin's own question at the bytes and immediately
      before the writer. The app answers it. Until this round an Audio Check's
      hold was asked at each road's send and again at its queued run, so a write
      already past those questions and waiting at the gate went out under a
      claim that opened while it waited. Codex's thirteenth recheck showed three
      such histories (Home's Tune ON, the automatic tuner's `atu start`, a
      memory recall). Now nothing reaches the radio past the hold.
    - **Files and symbols, in `FlexLib_API/FlexLib/`:**
      - `CommandConnection.cs`: the `CommandLine` struct (the decoded line: `C`
        or `CD`, the decimal sequence, `|`, the command; its connection, its
        authority, whether it is urgent, whether it is an unkey of the caller's
        own carrier, and the sending thread, all captured on the calling thread
        before any await; `IsStop`, `StopCommand`, `IsCompound`,
        `GoesWhateverTheAnswer`, `FramingLength` and the internal `Ticket`), the
        `CommandLineAdmission` delegate, `CommandLineOutcome`,
        `CommandWriteAuthority` (`Grant`, `Current`), and since round fifteen
        `CarrierCommand`, `CommandGrammar` (`Of`, `IsCompound`),
        `CommandLineOutcomeScope`, `FirstLineWatch` and `CommandLineTicket`. In
        `CommandCommunicationBase`: `LineAdmission` (the one registration),
        `LineFor` (which binds the write's ticket), the overload
        `AdmitAtTheBytes(CommandWritePin?, in CommandLine, out string?)`, the
        sender's scope (`BeginLineOutcome`, which returns a
        `CommandLineOutcomeScope`, and `TakeLineOutcome(scope, out why)`, with
        the parameterless `TakeLineOutcome(out why)` closing the innermost),
        `WatchFirstLine` (which returns a `FirstLineWatch`), and
        `ReportNotWritten`. `ReportRefusal`, `ReportWrite`, `ReportNotWritten`
        and `AdmitWrite` all take the line (`in CommandLine`) and tell its
        ticket; `AdmitWrite`'s three refusals tell it before the pin's callback
        runs. `NoteLineOutcome` and the static `FirstLineOutcome` are gone.
      - `TcpCommandCommunication.cs` (`Write`, `WriteAsync`) and
        `TlsCommandCommunication.cs` (`Write`): `var line = LineFor(...)` before
        `AdmitWrite`, the new `AdmitAtTheBytes` under the gate, and a connection
        with no writer reported through `ReportNotWritten`, since no byte went.
        TLS also reports a client with no writer while its session still reads
        Connected as not written, through `SslClientTls12.TryWrite(string, out
        string?, out bool noWriter)` (round fifteen; the two-argument
        `TryWrite` is kept and calls it).
      - `Radio.cs`: the internal `SendCommand(int, string, out string)` and
        `SendCommand(string, out string)`, which return 0, trace "(not sent:
        ...)" and count no bytes when the line was refused before any byte went;
        the public `SendReplyCommand(ReplyHandler, string, out string)`; the
        `_replyTable` entry removed when the send returns 0; `SendCommandAsync`
        finishing with `CommandNotSentException` (a local refusal, never a
        firmware code); the static `CommandNotSent` event, raised after the gate.
        The optimistic setters: `Mox`, `TXTune`, `ProfileGlobalSelection`,
        `ProfileTXSelection` and `ProfileMICSelection` (with
        `_profileSelectionSync`, the three report counts taken in
        `UpdateProfileListSelection`, and `PutProfileSelectionBack`).
      - `Xvtr.cs`: `MaxPower` with `_maxPowerSync` and `_maxPowerReports`,
        counted in `StatusUpdate`.
      - `Slice.cs`: `Freq` with `_freqSync` and `_freqReports`, counted in
        `SetFreqReply`, `AcceptTuneReply` and `StatusUpdate`'s `RF_frequency`.
    - **The app's half** is `Radios/FlexBase.CommandLineHold.cs`:
      `InstallCommandLineHold` (the one registration, made by the first
      `CheckPowerClaim`), `CommandLineHoldRefusal` (the fast path) and
      `CommandLineHeldRefusal` (the held path), reading only snapshots that
      `CheckPowerClaim` publishes outside the gate (`HoldRules`, its slice and
      transverter rosters, the published claims and check keys).
      `FlexBase.IsCarrierStart` and `FlexBase.IsRawTuneStart` read the same
      grammar as FlexLib's `CommandLine.StopCommand` (round fifteen).
    - **One grammar for stop and start (repair round fifteen, Codex's
      eighteenth recheck, blocking 1).** Until round fifteen `StopCommand` and
      `IsCarrierStart` were two tokenizers, and the vendor's own
      `cw key immediate 0` (`Radio.CWKeyImmediate(false)`) was read as a start
      by both, so it was refused while a check held. Now `CommandGrammar.Of`
      reads every command as `Stop`, `Start` or `Other`, and the fast path,
      the held path, the app's catch, FlexLib's catch when an admission throws,
      and the app's start decision all ask it. A value word `off`, `0` or
      `false` is off; anything else, missing or unreadable included, is on, so
      an unreadable carrier verb is held. Each OFF spelling FlexLib builds, with
      the vendor method that builds it:
      - `xmit 0`: `Radio.Mox = false`, `Radio.SendMoxOff`.
      - `transmit tune 0` (and the `tune=0` form): `Radio.TXTune = false`,
        `Radio.SendTuneOff`.
      - `atu bypass`: `Radio.ATUTuneBypass`.
      - `cw key 0 time=... index=... client_handle=...`: `Radio.CWKey(false, ...)`.
      - `cw ptt 0 time=... index=... client_handle=...`: `Radio.CWPTT(false, ...)`.
      - `cw key immediate 0`: `Radio.CWKeyImmediate(false)`.
      - `cwx clear`: `CWX.ClearBuffer`.
      - `cwx erase N` and `cwx erase N M`: `CWX.Erase(int)` and `CWX.Erase(int, int)`.
      - `transmit set inhibit=1`: `Radio.TXInhibit = true`.
      - `transmit bandset N inhibit=1`: `TxBandSettings.IsPttInhibit = true`.
      Each ON spelling: `xmit 1` (`Radio.Mox = true`), `transmit tune 1`
      (`Radio.TXTune = true`), `atu start` (`Radio.ATUTuneStart`),
      `cw key 1 ...` and `cw ptt 1 ...` (`Radio.CWKey(true, ...)`,
      `Radio.CWPTT(true, ...)`), `cw key immediate 1`
      (`Radio.CWKeyImmediate(true)`), `cwx send "..."` and `cwx send "..." N`
      (`CWX.Send`), `cwx insert ...` (`CWX.Insert`), `cwx macro send N`
      (`CWX.SendMacro`), and `tgxl autotune handle=...` (`Tuner.AutoTune`,
      read as a start because it needs the interlock ready and the transmit
      antenna on the tuner's port, so it asks the radio for a tune carrier).
      `atu clear`, `atu set ...`, `cwx delay`, `cwx wpm`, `cwx qsk_enabled`,
      `cwx macro save`, other `cw` verbs and other `tgxl` verbs are neither.
    - **One command per line (round fifteen, blocking 3).** A line carrying a
      line break inside it (after its own ending is taken off) is COMPOUND,
      and it is judged as a whole before any exemption, in the app's path and
      FlexLib's catch alike. While a check holds, a compound line goes only
      when every command in it is a stop (`CommandGrammar` classifies each
      one as a stop); anything else in it is refused, whether or not the line
      is urgent or an unkey (`CommandLine.GoesWhateverTheAnswer`). The reason: a stop is exempt because ending a
      carrier is always safe, and that never vouches for a second command
      written with it, so `cw key 0 ...\nC81|xmit 1` cannot ride the stop
      through. Outside a hold a compound line is never refused: the holder
      check comes first. No FlexLib producer builds one except where user text
      carrying a line break is embedded in a command (CW text, a memory or
      profile name).
    - **The rosters' lifetime (round fifteen, blocking 2).** A claim's slice
      and transverter rosters are held by reference: the open claim holds
      them from its opening, and each check key of its holds them for as long
      as it is in the early-return set (`s_lineKeys`), from
      `NoteKeyPowerClaim` to its retirement, its OFF, or a connection change.
      The last holder to settle retires the subscriptions. Until round fifteen
      the claim's close unsubscribed them while its written key still held,
      so the bytes read a frozen roster for the rest of the key's life. The
      setter's `DriveInForce` and the question at the bytes read one drive
      (`DriveFromRoster`), so they cannot disagree about whether a transverter
      exists. A transverter missing from the roster is judged by the radio's
      settled word on the current object only (round sixteen, below): a
      lowering at or under that word, lowered by every other drive in flight,
      goes; a raise, or any drive with no such word, is refused. Until round
      sixteen it was judged by the connection's evidence for the index alone,
      which a removed transverter's word, or the line's own pending record,
      could satisfy. A slice tune of an
      index missing from the roster is refused while held, since its
      designation and band are unknown. FlexLib puts a new slice in its list
      with a `SliceList` property change (`Radio.AddSlice`) before
      `SliceAdded`, which waits for its panadapter, and the roster follows
      both. Since round seventeen a slice in the roster is read only once its
      first status has been applied, and never half way through a status (see
      "The lifetime boundary" below), so a tune written before FlexLib has
      applied the slice's first status is refused too.
    - **The evidence's lifetime (repair round sixteen, Codex's nineteenth
      recheck).** Round fifteen's rule above for a transverter missing from
      the roster read the connection's drive evidence by index alone, and
      that evidence outlived the object: `TransverterDriveEvidence.Received`
      dropped nothing on `in_use=0`, so a removed transverter's +5 authorised
      a +2 to an index with nothing there, and a drive sent through
      `FlexBase.SendReplyCommandRecorded` was authorised by its own pending
      entry, recorded before its bytes. Now:
      - **The radio's word belongs to one object.** A status line carrying
        `in_use=0` ends the evidence for that index
        (`TransverterDriveEvidence.Removed`, `SliceTuneEvidence.Removed`): the
        last word goes, and the removal's place in `EvidenceOrder` is kept
        (`Drive.RemovedAt`, `Tunes.RemovedAt`). A reply to a drive or tune
        recorded before that place never becomes the word on whatever object
        holds the index next; refused, it is dropped. A connection change
        starts a new book, as before.
      - **Our writes in flight outlive the removal, as lowerers only.** A
        drive or tune of ours still unresolved is a command to an index, and
        the radio runs it on whatever object holds the index when it arrives,
        so it still lowers every drive bound read for that index and is still
        one more band the slice there may be on. It never authorises anything.
        So the evidence is keyed by index plus the place of the last removal,
        not cleared at it: clearing would drop a write the radio may yet run on
        the re-created object, and leave the bound above it.
      - **A transverter missing from the roster is judged by the radio's
        settled word on the current object only**
        (`TransverterDriveEvidence.Snapshot.SettledBound`): its status since
        the last removal, or a drive of ours recorded since then that its reply
        accepted, lowered by every other pending drive. With no such word every
        drive to it is refused while held, a lowering included: there is
        nothing on the air to lower. A refused lowering never leaves a carrier
        up, because every stop goes whatever the hold says (guarantee 1).
      - **A line's own record never authorises it.** The recorded send hands
        its drive's token to its own line as `CommandWriteAuthority`
        (`FlexBase.RecordedLine`, carrying any authority already granted on
        the thread), and the question at the bytes reads every bound without
        that entry (`CheckPowerClaim.RefusalAtTheBytes` with the own token).
        Other pending entries still lower the bound.
      - **A memory recall** in flight when a slice is removed stays open for
        that index unless its own yes had already arrived: it may yet run on a
        slice created at the index. Until round sixteen any removal settled it.
      - **A drive queued from a transverter removed before its bytes** is
        judged at the bytes against the roster and the evidence as they stand
        then: the roster follows FlexLib's `XvtrRemoved`, raised synchronously
        by `Radio.RemoveXvtr` while the removal's status is parsed.
      - **FlexLib's parser reads a status line before the books do.** `Radio`
        subscribes to the transport's `DataReceived` at connect, before
        `InterlockReports.Watch`, and both run in `PublishData` under
        `ConnectionSync`; the question at the bytes takes no lock. So a claim's
        roster drops a removed transverter before the drive book reads the
        removal, and a drive reaching its bytes in between saw no transverter
        and the dead word. Round sixteen ended the book's word from the claim's
        `XvtrRemoved` handler; that closed the window only for subscribers
        after the claim's, and the rig's own handler runs first (Codex's
        twentieth recheck). Since round seventeen the word ends in FlexLib's
        parse of the removal itself, and the claim's handler only refreshes
        the roster (below). The slice book needs no such step: a slice missing
        from the roster, or ended, is refused while held, and a stale word is
        one more conjunct of the band gate.
    - **The lifetime boundary (repair round seventeen, Codex's twentieth
      recheck).** The check at the bytes reads the claim's rosters and the
      evidence books lock-free, while FlexLib changes its lists and raises
      its events in the middle of its own parse and the app's records catch
      up afterwards. Two windows were proven: a new slice was published
      (`SliceList`) before its first status was applied, reading as a receive
      slice at 0 MHz, so a tune of any band passed; and a removed
      transverter's word still authorised a drive in every `XvtrRemoved`
      subscriber that ran before the claim's, the rig's own included. The
      class, not the two instances, is closed by FlexLib marking the boundary
      where it happens, and the app reading anything short of a settled,
      living object as unknown, which is refused while held exactly like an
      index the roster does not hold. Outside a hold nothing changes.
      - **`Slice` (`Slice.cs`):** `StatusSequence` (odd while any status is
        being applied, a seqlock), `StatusBeingApplied` (a count of the
        statuses running, so a status applied from a subscriber inside
        another, or on another thread, keeps it set), `FirstStatusPending`
        (set by `Radio.ParseStatus` for a slice it is creating, BEFORE
        `AddSlice` publishes it; cleared once its first status has been
        applied, unless that line was a `waveform_status`, which the vendor
        applies to no field), and
        `LifeEnded` (set by `Radio.RemoveSlice` and `RemoveAllSlices` under
        the list's lock BEFORE the slice leaves the list). The vendor's
        `StatusUpdate` body is now `StatusUpdateCore`; `StatusUpdate` (and,
        since round eighteen, `StatusUpdateFromRadio`, both through one
        private body) marks the span around it and runs the vendor's readiness check
        (`CheckReady`, which raises `SliceAdded`) after the span, as it
        always ran last. A `waveform_status` line still skips the readiness
        check, as the vendor's early `return` did.
      - **`Xvtr` (`Xvtr.cs`):** `LifeEnded`, set (`EndLife`) by
        `Radio.ParseStatus` the moment it parses `in_use=0` for an index it
        holds, and by `Radio.RemoveXvtr` under the list's lock (`Disconnect`),
        BEFORE the object leaves the list and before any `XvtrRemoved`
        subscriber runs.
      - **`Radio` (`Radio.cs`):** the static hook `XvtrLifeEnding`
        (`Action<Radio, CommandConnection, int>`), told on the parsing thread
        with the connection the status arrived on, right after the object is
        ended and before it leaves the list, and also for an index the list
        does not hold; a hook that throws is traced and never stops the
        parse. The app's one registration
        (`TransverterDriveEvidence.InstallLifetimeHook`, installed by the
        book's first use, so before any word can be recorded in it, claim or
        no claim, and again harmlessly by `InterlockReports.Watch`) ends
        the drive book's word there (`TransverterDriveEvidence.Removed`). That
        is the ONE place the word ends: the claim's `XvtrRemoved` handler no
        longer ends it, and the book's own reading of `in_use=0` (`Received`)
        is not a report and does nothing.
      - **The app's reading.** `CheckPowerClaim.SettledRead` reads a slice
        only when no status is being applied, its first status has been
        applied and its life has not ended, and only if none of that changed
        while it read, so every reading is one coherent status; it retries a
        few times without yielding or waiting, and a status being applied on
        the asking thread (a subscriber inside the parse) is refused. It is
        used for the slice tune at the bytes
        (`TransmitSliceTuneAtTheBytes`), the route slice's antenna and
        designation, and every other slice's designation and owner in the
        key's own pin question (`RouteRefusalNow`, `DesignationRefusalNow`).
        `DriveFromRoster` skips an ended transverter, and while the roster
        still holds one at the index it reads the index as unknown, not by
        the book: the object is ended before its word is, so neither the dead
        cache nor a word that has not ended yet can authorise. The route's
        rules carry the route's slice object (`HoldRules.RouteObject`), so a
        command to the route's index is the check's route only while that
        object lives.
      - **Noel's three conditions hold.** Nothing here takes a lock, waits or
        speaks: the marks are a volatile flag and an interlocked counter, and
        the reading is lock-free (guarantee 2). Every stop still goes
        whatever the answer (guarantee 1), and a line refused for an unknown
        object reaches its sender exactly as any other refusal (guarantee 3).
      - **What an unknown object costs.** A tune or a drive written to a
        slice or transverter whose status is mid-parse, or before its first
        status, is refused while held; it is microseconds on the parse thread.
        A key whose route slice, or any other slice, is mid-status at that
        instant is refused too, the check's own key included: the conservative
        direction. Round seventeen read any applied first status as the
        radio's word, whatever keys it carried; that was wrong (Codex's
        twenty-first recheck, below), and since round eighteen a settled
        status is necessary but not enough: each field the hold reads must
        also have been reported.
    - **Positive evidence (repair round eighteen, Codex's twenty-first
      recheck).** A slice's safety field is known only when the radio has
      positively reported THAT KEY in the object's life; anything else is
      unknown, and an unknown field is refused while held, exactly as an
      unknown object is. Outside a hold nothing changes.
      - **Why.** FlexLib's `Slice` holds a default in every field until the
        radio reports its key (receive, 0 MHz, no antenna, owner 0), and the
        radio's first line for a slice is often partial. The 8600 bench of
        2026-11-08 (`control-hold.log`, 08:24:48.674): slice 0's first line
        carried mode, filter and AGC only, three more partial lines followed,
        and the full line with `tx=1`, `RF_frequency`, `client_handle` and
        `txant` came 19 ms later. Four `probe999` captures began with
        `pan=0x40000000 mode=CW qsk=1 tx=1`, no frequency, owner or antenna,
        and the full line came 5 to 7 ms later. Round seventeen counted the
        first applied line as known, so a default was read as the radio's
        word: a cross-band tune of a slice about to be designated transmit
        passed, and so did the key's route question. Two more forms of the
        same mistake: a status a subscriber interrupts part-way leaves some
        keys applied and later ones not, with the depth back at zero; and
        `StatusUpdateCore` returns normally for a line whose keys it ignored
        or could not parse.
      - **Where it lives: FlexLib (Route A), on the object.** `Slice.Reported`
        (`SliceReported` flags: `Designation` for `tx`, `Frequency` for
        `RF_frequency`, `TransmitAntenna` for `txant`, `Owner` for
        `client_handle`), in `Slice.cs`. The evidence is built from the
        line's parsed key-value pairs (`Slice.ReportedBy`, which reads them
        exactly as the vendor's body does: the same split, key match and
        validity tests, nothing after a `waveform_status` word), never from
        the object's fields after its subscribers ran. Not the app's books:
        they read the line after FlexLib's parse, so they cannot know what the
        object holds while the parse runs, and the check reads the object.
      - **When it changes.** Only inside the status sequence's odd span, so a
        settled reading sees the evidence and the fields of one status. A
        line `Radio.ParseStatus` delivered (`Slice.StatusUpdateFromRadio`)
        adds the fields it carried once the WHOLE line has been applied. A
        line a subscriber interrupts clears the fields it carried, whatever
        its source: the object may hold any mix of its old and new values for
        them, so neither "all recorded" nor "not counted" would be true of the
        object (the brief allowed either; the first would read a half-applied
        field as reported, the second would leave the earlier report's bit on
        a field the line may have changed). A new object starts with none, so
        a slice re-created at an index starts unknown.
      - **What is not a report.** The optimistic setters (`TXAnt`,
        `IsTransmitSlice`, `Freq`'s after-write cache), `AcceptTuneReply`, and
        a status applied by a caller outside the parser (the public
        `Slice.StatusUpdate`: `FlexLibRestoreCache.Accept` after a success
        reply, the repeater offset) change values and never make a field
        known. Round fourteen's recorded limits on the setters stand; their
        caches are still read (as values, under known bits), which is the
        conservative side for the designation round six relies on.
      - **The app's reading.** `CheckPowerClaim.SettledRead` now takes the
        fields it needs and always needs the designation; a field needed only
        on one branch is tested inside the reading against the same settled
        `Reported`. The slice tune at the bytes needs the designation, and for
        a transmit slice the frequency. The route slice needs its designation
        AND its transmit antenna for the route to count as asserted. Another
        slice needs its designation; designated transmit, it is another
        client's only with its owner reported too (on top of round seven's
        rule: the owner book and the object's handle agree).
      - **The snapshot, considered and not built.** Codex suggested an
        immutable per-object snapshot of the known fields, published at the
        end of each status, read instead of spinning on the sequence. It is
        not at least as safe, so the sequence stays. (1) Published at the
        end, a subscriber inside the parse reads the previous word while
        reacting to the new line: round seventeen's half-applied test (a
        receive slice whose line moves it to 7.1 and designates it transmit,
        asked at `Freq` for a 21.2 tune) would pass, judged by a word the
        line in hand already contradicts. That is not the network race; the
        command is caused by the status. (2) The hold reads FlexLib's values
        with the optimistic setters' caches in them on purpose (round six: a
        designation in flight through FlexLib's own setter reads as
        transmit), and a snapshot of reported values drops that. (3) The
        snapshot's publication order is not the object's application order
        under a nested or overlapping status (Codex's own control builds
        exactly that: the object ends designated, the last line begun said
        receive). A snapshot published at the START of a line and conjoined
        with the object's fields might be at least as safe; it was not shown
        to be this round, and it would change what Codex's controls assert.
        Round seventeen's cost therefore stands: a key is refused if a slice
        is mid-status at its bytes. Measuring that is for the bench.
      - **Fixtures.** The test fixture's built slice
        (`VendorRadioFixture.NewSlice`) carries all four as reported, as a
        real slice's full line does (`MarkReported` takes any away); status
        lines that model a receive slice say `tx=0` outright.
    - **Each send's outcome belongs to that send (round fifteen).** Every
      write carries a ticket bound when it begins (`LineFor`, on the calling
      thread, before any await): the innermost sender scope if no line has
      begun in it yet, and every open first-line watch. The outcome is told
      only there, once. So a send nested in a pin's refusal or written
      callback, whether it opens its own scope or writes raw, can neither take
      nor overwrite its caller's result. `Radio.SendCommand` opens its scope
      and closes it even if the write throws. The binding (`BindTicket`) does
      not tell a synchronous write from an asynchronous one: a `WriteAsync`
      line binds the innermost unclaimed sender scope on its calling thread,
      if one is open, and its open first-line watches, like any other line,
      and its outcome reaches them from whichever thread finishes it. So a
      raw `WriteAsync` under a scope opened by hand and not yet claimed takes
      that scope's first line. No FlexLib path does that today
      (`WriteAsync` has no caller in FlexLib, and `Radio.SendCommand`'s
      scope is claimed by its own write). The pin's callbacks mean what they meant: `OnWritten` runs
      when the writer returned.
    - **The guarantees, each pinned by a test.**
      1. An OFF is never stopped: an urgent write, an unkey of the caller's own
         carrier, a stop (every OFF spelling above, read by `CommandGrammar`)
         and every lowering the hold's own rule reads
         as one go: a power of 0, a transmit power at or under what the check
         holds once the radio has reported it (or under its promise), a tune
         power at or under the check's, a drive at or under the drive in force.
         A transmit power below the check's but before the radio has reported
         the check's is refused, as it always was at the setter. An admission that
         throws still lets an urgent write, an unkey or a stop through, and
         refuses everything else; a compound line goes then only when every
         command in it is a stop. Item 25's urgent priority is unchanged.
      2. Nothing waits. With no claim and no check key that may hold, the
         question reads two published references and returns (measured: no
         allocation over 10,000 calls, about 4 ns a call). While something
         holds, it reads published, immutable snapshots only: no lock (not
         `ConnectionSync`, the claim's lock, `_xvtrs`, `_slices` or the dispatch
         gate), no I/O, no speech, no callback.
      3. The sender is told: `SendCommand` returns 0, the reply entry is
         removed exactly once, the async caller finishes with
         `CommandNotSentException`, and the outcome is published after the gate.
      4. The optimistic setters learn the outcome. `Mox`, `TXTune` and the three
         profile selections still cache before the send, and on a refusal put
         back only their own value, only while no report of that property has
         arrived since; they raise nothing on a refusal. `Xvtr.MaxPower` and
         `Slice.Freq` (and its diversity child) now cache only AFTER the line
         was written, and not at all if a report arrived meanwhile, because the
         admission at the bytes judges a drive and a band change against the
         values the radio holds; a speculative cache would let a raise judge
         itself.
      5. The app settles what was never written (Tune, the automatic tuner's
         start, a memory recall's landing), each through its own
         `FirstLineWatch`.
      6. A hold-sensitive line that cannot be read is refused while something
         holds; check-free traffic passes.
      7. The TLS keepalive (`SslClientTls12.PingEvent`) and the disconnect
         control byte (`\x04`, both adapters' `Disconnect`) are not asked.
    - **Re-check after an upgrade.** Merge, never blind-copy. (a) Every write
      path of every adapter builds its line before `AdmitWrite` and asks the new
      `AdmitAtTheBytes` under the gate, and a new adapter or a new write path
      must do the same, or it bypasses the hold. (b) No new FlexLib write
      bypasses `Write`/`WriteAsync`. (c) The five setters above keep their
      outcome handling, and any NEW optimistic setter whose line the hold judges
      by value (a drive or a frequency) caches after the write. (d) A new
      carrier-starting command (anything that keys) and a new stop go in
      `CommandGrammar` in `CommandConnection.cs`, the one grammar
      `CommandLine.StopCommand`, `FlexBase.IsCarrierStart` and
      `FlexBase.IsRawTuneStart` read; never a second tokenizer.
      (e) The reply-table removal and `SendCommandAsync`'s exception survive.
      (f) Grep the new FlexLib for every command it builds starting with
      `xmit`, `transmit tune`, `transmit set inhibit`, `transmit bandset`,
      `atu`, `cw key`, `cw ptt`, `cwx` and `tgxl`, and compare each with the
      OFF and ON lists above; a new spelling, or a new verb under one of those
      words, is classified in `CommandGrammar` with a row in
      `CommandLineHoldTests.RoundFifteen.cs`. (g) A new FlexLib producer that
      writes more than one command in one line is read by the compound rule;
      confirm that is what it should be. (h) A new adapter or write path binds
      its ticket with `LineFor` before anything can report, and passes the line
      to every report. (i) FlexLib still ends a transverter's or a slice's life
      only with a status carrying `in_use=0`, by `s.Contains("in_use=0")`, and
      still creates a new object for the next status at that index
      (`Radio.ParseStatus`, cases `xvtr` and `slice`); the evidence books
      read the same key (the transverter book by the same substring test, the
      slice book as a whole token of the status). A new removal signal (another key, a reply, a list
      reset) must end the evidence too, and the object's life with it, at
      the same point. (j) `Radio.RemoveXvtr` still raises
      `XvtrRemoved` synchronously, and `Radio.AddXvtr` still raises
      `XvtrAdded` after the new object's first status has been applied, so the
      roster and the evidence change on the same status line. If `Radio` ever
      stops subscribing to its transport before the app's readers do, the
      parser-to-reader order above changes; the drive book's word no longer
      depends on it (it ends inside the parse), but the slice book's does.
      (k) The lifetime boundary: `Radio.ParseStatus` still ends a
      transverter's life and then tells `XvtrLifeEnding` BEFORE `RemoveXvtr`,
      for every `in_use=0` line including an index it does not hold; still
      marks a slice it creates `AwaitFirstStatus` BEFORE `AddSlice`;
      `RemoveSlice`, `RemoveAllSlices` and `RemoveXvtr` still end the life
      inside the list's lock before the removal; and every status reaches a
      slice through `Slice.StatusUpdate` or `Slice.StatusUpdateFromRadio`,
      never `StatusUpdateCore` directly.
      A new way into a slice's or a transverter's list (another add, a reset,
      a re-index such as `Slice.UpdateIndex`, which has no caller today) must
      make the same marks, or the check reads a half-built object as known.
      (l) Positive evidence: `Radio.ParseStatus`, case slice, still delivers
      the radio's line through `Slice.StatusUpdateFromRadio`, and no other
      path does; `Slice.ReportedBy` still reads `tx`, `rf_frequency`, `txant`
      and `client_handle` exactly as the vendor's body applies them (compare
      the four `case` blocks, their validity tests, and the
      `waveform_status` stop), and a new key that changes one of those four
      fields (or a new safety field the hold reads) gets a bit. A new FlexLib
      path that sets one of those fields from a radio line outside
      `StatusUpdateCore` must record it too, or the field stays unknown and
      the hold refuses (safe, but a regression to find).
    - **Facts an upgrade must not lose** (recorded this round, true before it):
      - The FlexLib sequence number is not evidence of a write. `SendCommand`
        returns it whenever the line was not refused before its bytes,
        including after a writer that failed.
      - `CommandCommunicationBase.ConnectionChanged` is raised under
        `ConnectionSync`.
      - `CommandWritePin.Admitted` is counted after every admission question of
        `AdmitWrite` and BEFORE the question at the bytes, so an admitted write
        can still be refused at the bytes.
      - A refusal at the bytes and a writer failure look the same on the pin
        (both end in `Refuse`). The line outcome tells them apart:
        `NotWritten` against `Failed`.
      - `Xvtr.StatusUpdate` is public and sends nothing. The app calls it to
        move FlexLib's drive cache to the radio's acknowledged word
        (`FlexBase.FollowDriveCache`), also after a refusal or a withdrawal, and
        since this round only under `ConnectionSync`, bounded by
        `CommandWritePin.SerializeBound`.
      - `Xvtr.MaxPower`'s clamp and its line format are mirrored in the app
        (`FlexBase.ClampedTransverterDrive`,
        `CheckPowerClaim.PowerRoute.TransverterDriveCommand`). A change to
        either in FlexLib must be made in both places.
      - `TcpCommandCommunication.WriteAsync` has no caller in FlexLib today;
        its line outcome is told through its ticket, on whichever thread
        finishes it.
      - FlexLib raises `SliceAdded` only once a slice's panadapter is ready
        (`Slice.CheckReady`), well after the slice is in `SliceList`; the
        `SliceList` property change is the earlier signal.
    - **Pinned by** `Radios.Tests` `CommandLineHoldTests` (each guarantee, the
      real TCP adapter, the fast path measured, the held path under every lock,
      and this entry's structure; round fifteen's grammar, compound lines,
      rosters and outcome scoping in `CommandLineHoldTests.RoundFifteen.cs`,
      on the real TCP and TLS adapters; round sixteen's evidence lifetime,
      own record and unknown transverter, with Codex's nineteenth-recheck
      probes, in `CommandLineHoldTests.RoundSixteen.cs`; round seventeen's
      lifetime boundary, every window asked from a subscriber before the
      claim, after it and from inside the parse, in both phases, with Codex's
      twentieth-recheck probes, in `CommandLineHoldTests.RoundSeventeen.cs`;
      round eighteen's positive evidence, the 8600's real partial-then-complete
      orders in both phases, the interrupted status and what is not a report,
      with Codex's twenty-first-recheck probes, in
      `CommandLineHoldTests.RoundEighteen.cs`), `CheckHoldDirectionTests.Round17_withdrawal_between_vendor_status_and_book_can_overwrite_the_new_cache`,
      `TransportWriteOrderTests` (the adapters' call sites), and
      `JJFlexWpf.Tests` `CheckPowerAcceptedBeforeKeyTests.LineHold.cs` (Codex's
      three histories).
    - **When it could be removed.** If FlexLib offers a conditional write asked
      at the moment of writing, with its outcome told to the sender.

36. **Redundant and dead-wood packages removed from the vendor tree
    (2026-12-21, ruled by Noel 06:31 and 06:53: "Let's remove the redundant
    packages in flexlib as a trackable patch")**. A fresh vendor drop brings all of
    these back, so re-apply every part. Each project-file and source edit carries a
    `JJFlex patch, MIGRATION.md item 36` marker.
    - **Delete four references the shared framework already supplies** (the six
      `NU1510` warnings): `System.Collections.Immutable` in `FlexLib/FlexLib.csproj`
      and `UiWpfFramework/UiWpfFramework.csproj`; `System.ValueTuple` in
      `UiWpfFramework.csproj` and `Util/Util.csproj`; `System.Text.Json` and
      `System.Runtime.CompilerServices.Unsafe` in `Util.csproj`.
    - **Exclude FlexRadio's store API client and drop its two packages.**
      `Util/Util.csproj` gains `<Compile Remove="BigCommerce.cs" />` (beside the
      existing `BindingProxy.cs` exclusion) and loses `RestSharp` and `Nito.AsyncEx`.
      `BigCommerce.cs` was their only user, and nothing references it.
    - **Exclude SmartSDR's push-notification renderer and drop QRCoder.**
      `UiWpfFramework/UiWpfFramework.csproj` gains
      `<Compile Remove="Utils\ContentBlocksToFlowDocument.cs" />` and loses
      `QRCoder` and `QRCoder.Xaml`. In `UiWpfFramework/Utils/ValueConverters.cs`,
      the two `using QRCoder` lines and the `UrlToQrConverter` class sit inside
      `#if JJFLEX_KEEP_QR`, which nothing defines. The renderer was the converter's
      only user, and nothing in JJ Flexible references the renderer.
    - **How the absence was established**, 2026-12-21 on main `7c69f3e3a`: `git grep`
      over `*.cs`, `*.vb`, `*.xaml` and project files finds `Nito.` and `RestSharp`
      only in `BigCommerce.cs`, QRCoder only in `ValueConverters.cs`, and
      `BigCommerce`, `ContentBlocksToFlowDocument` and `UrlToQr` nowhere outside
      their own files and each other (control: `Netify`, kept, is found in
      `SmartSDRNetwork.cs`).
    - **On the next drop**, re-run that search before re-applying: if FlexRadio has
      started calling any of these from code we build, keep that package and drop
      that part of the patch.
    - **What it removes from the shipped output:** eleven DLLs, about 630 KB
      (QRCoder, QRCoder.Xaml, RestSharp and eight `Nito.*`), plus QRCoder's
      transitive `System.Drawing.Common` 6.0.0 and `Microsoft.Win32.SystemEvents`
      6.0.0 in Util and Vita.
    - **Re-applied at the 4.3.19 upgrade (2026-12-21).** The search above was
      re-run on the merged tree first and found no new user of any of the
      removed packages or files (control: `Netify` still found in
      `SmartSDRNetwork.cs`). 4.3.19 changes `Util.csproj`, `UiWpfFramework.csproj`
      and `Vita.csproj` only to add a plain `net8.0` target with its own item
      groups, which this tree does not build (one Windows target, see the
      upgrade procedure below), so those three project files are unchanged here
      and the patch stands as it was. In `ValueConverters.cs` the vendor moved
      `EnumDescriptionTypeConverter` into a file of its own and added
      `NotNullToBooleanConverter`; the merge was clean and the
      `#if JJFLEX_KEEP_QR` blocks are intact.

37. **The four 4.3 subscriptions, gated at a 4.3 firmware floor (2026-12-21,
    the 4.3.19 upgrade)**: keep the comment-marked JJFlex patch in
    `FlexLib_API/FlexLib/Radio.cs`, just before FlexLib's "subscribe for status
    updates" block: `v43SubsMinVersion` (`FlexVersion.Parse("4.3.0.0")`) and
    `firmwareSupports43Subs`, and the `if (firmwareSupports43Subs)` in front of
    each of `sub cw all`, `sub ntp_sources all`, `sub preset all` and
    `sub ha_api system`. Stock 4.3.19 sends all four to every radio. It extends
    the v4.2.18 audio fix that sits beside it (`newSubsMinVersion`,
    `firmwareSupportsNewSubs`), which exists because subscriptions older
    firmware does not know cost it its audio; that gate is one of the patches
    #1466 records as missing from this list.
    - **The floor is a choice, and it is not measured.** 4.3.0.0 is the lowest
      version that can carry what the four subscriptions ask for (the CW decoder,
      NTP sources, presets and the HA API arrived with SmartSDR 4.3). Whether a
      4.2.x radio actually loses anything when it receives them has NOT been
      measured; the gate is the safe default until it is. A firmware older than
      the floor gets none of the four, so FlexLib's CW decode, NTP source and
      preset lists stay empty there, which is also all such firmware can offer.
    - **Re-apply after an upgrade.** Merge, never blind-copy, `Radio.cs`. A
      subscription a later FlexLib adds goes behind a floor of its own, at the
      firmware that introduced it.
    - **When it could be removed.** When it is measured that firmware below the
      floor ignores these subscriptions harmlessly, or when JJ Flexible stops
      supporting firmware below 4.3.

38. **A comma list in the interlock source is no source, as in 4.2.20
    (2026-12-21, the 4.3.19 upgrade)**: keep the comment-marked JJFlex patch
    in `Radio.ParsePTTSource` in `FlexLib_API/FlexLib/Radio.cs`, the one line
    that returns `PTTSource.None` when the field holds a comma. FlexLib 4.3.19
    rewrote the parser to read a list such as `MIC,SW` as its first known
    token; 4.2.20 read any list as no source, and its interlock parser then
    skipped the field, so `Radio.PTTSource` kept what it held.
    - **Why it is kept.** The stranded-Tune safety (#1452,
      `FlexBase.StrandedTune.cs`) was built and reviewed through its repair
      rounds on the 4.2.20 reading: a composite source is one FlexLib cannot
      read, so a fall decided on it stays stranded, with its warning and its
      Stop, and is never unkeyed by itself. Under 4.3.19's reading a `MIC,SW`
      line becomes `Mic`, which that code treats as not a tune, and seven
      `StrandedTuneKeyTests` cases fail: the strand, its warning and its Stop are
      withdrawn while the radio still names our handle transmitting. A library
      upgrade must not change a transmit-safety judgement by itself, so the
      4.2.20 reading stays until that judgement is made on purpose.
    - **What it does not undo.** Single tokens parse as the vendor wrote them,
      including 4.3's new `VOX` token (the radio reported VOX as `SW` before
      4.3). The raw list is still read by the app's own reading
      (`PttSourceReading`, through `FlexBase.WatchPttSource`), which is how a
      hardware line beside the app's key is seen.
    - **Pinned by** `Radios.Tests` `StrandedTuneKeyTests` (the composite cases)
      and `PttSourceReadingTests`, both unchanged from 4.2.20.
    - **When it could be removed.** When the stranded-Tune code is changed, on
      purpose and reviewed, to judge a composite source from the radio's raw
      list, after which FlexLib's own list reading can be taken.

39. **The four vendor projects target .NET 11 (2026-12-21, 4.3 step 2 track A,
    #1271).** A fresh vendor drop brings back
    whatever framework FlexRadio targets, so re-apply this after every drop.
    - **The four lines:** `<TargetFramework>net11.0-windows</TargetFramework>` in
      `FlexLib/FlexLib.csproj`, `UiWpfFramework/UiWpfFramework.csproj`,
      `Util/Util.csproj` and `Vita/Vita.csproj` (each was `net10.0-windows`; on
      FlexLib 4.2.20 they sit at lines 23, 15, 14 and 12). Nothing else in those
      files changes for the framework move.
    - **Why it is a patch at all:** the app builds self-contained with one
      runtime, so every project in the solution must target the same framework
      as `JJFlexRadio.vbproj`. A vendor project left on an older framework still
      builds against the newer runtime, which hides the mismatch until something
      the older target lacks is called.
    - **Not touched:** `FlexLib_API/ComPortPTT` targets .NET Framework 4.0
      Client, is in no solution we build, and was left as it came.
    - **On the next drop**, set the four lines to whatever `JJFlexRadio.vbproj`
      targets then, and run the integration pass's build. If FlexRadio has
      itself moved past that framework, the app follows FlexLib, not the other
      way round, and that is a ruling for Noel.
    - **When it could be removed.** When FlexRadio ships FlexLib targeting the
      framework the app targets.

## Other vendored trees — NOT FlexLib, but they carry patches too

FlexLib is not the only vendor code in this repo, and a patch in one of the
others is easier to lose precisely because nobody is looking for it during a
FlexLib drop. Recorded here so a future upgrade of the tree in question finds it.

- **`P-Opus-master` — read-only `Lookahead` on the encoder (applied 2026-09-01,
  Sprint 43 Track J, #462).** `P-Opus-master/OpusEncoder.cs` gains one getter
  reading `OpusCtlGetRequest.LookAhead`, which the vendor enum already listed
  and no property exposed. Purely additive; no vendor line is modified. It
  exists because the codec's algorithmic delay — the frame duration plus the
  lookahead — could otherwise only ever be quoted as a range from the Opus
  specification, while libopus has always been willing to state it exactly. The
  figure is logged once per stream open by `JJPortaudio/JJPortaudio/Audio.cs`,
  alongside the bitrate libopus chose. Re-apply after any P-Opus drop; nothing
  breaks without it except the honesty of that trace line.
- **`PortAudioSharp-src-0.19.3` — one event handler moved out of a Designer
  file (applied 2026-12-21, 4.3 step 2 track A, #1271).** .NET 11's Windows
  Forms analyzer reports `WFO3001` as an ERROR when a `*.Designer.cs` partial
  holds a hand-written member, and that stopped the build.
  `ApiHostSelectionFormLoad` moves, unchanged, from
  `src/PortAudioSharp/ApiHostSelectionForm.Designer.cs` to
  `ApiHostSelectionForm.cs` beside it; `InitializeComponent` still wires it to
  `Load`. No behaviour changes. Re-apply after any PortAudioSharp drop, or the
  build fails on .NET 11 and later.

## Upgrade procedure that worked for 4.2.20 → 4.3.19 (2026-12-21)

The same three-way merge as the 4.2.18 → 4.2.20 procedure below, at a much
larger scale: 36 numbered items carried, and four files carrying thousands of lines of
our patches. Items 37 and 38 were added at this upgrade; item 39 (.NET 11) came
with the move to .NET 11 that merged just before it. What changed and
what was learned:

1. **Never pull a tree from `track/flexlib-42`, and never merge main into it.**
   The patched tree is main's own `FlexLib_API`. The pristine drops sit outside
   the repo, read-only: `C:\dev\flexlib-api-4.2.20` (base) and
   `C:\dev\flexlib-api-4.3.19` (theirs).
2. **Classify every file three ways before touching any**, with line endings
   normalized to LF and a byte-order mark stripped on all three sides (the repo
   stores LF and checks out CRLF; the vendor zips mix CRLF and LF, and some
   4.3.19 files ship LF). 4.2.20 → 4.3.19: 11 files changed on both sides
   (`API.cs`, `Discovery.cs`, `FlexLib.csproj`, `Radio.cs`, `Slice.cs`,
   `TcpCommandCommunication.cs`, `Xvtr.cs`, `UiWpfFramework.csproj`,
   `Utils/ValueConverters.cs`, `Util.csproj`, `Vita.csproj`); 11 changed only by
   us; 34 changed only by the vendor, seven of them new files, copied
   byte-for-byte from the drop; 95 identical.
3. **`git merge-file` each both-sides file**, then resolve by reading. Conflicts
   at 4.3.19: `Discovery.cs` 1 (the vendor's per-packet `try` wrapped around our
   diagnostic traces), `Radio.cs` 3 (the nickname setter, the CW profile case
   beside our patched microphone case, the `udp_register` handle format),
   `Slice.cs` 7 (two were both sides adding beside each other; five were item 34,
   resolved to the vendor), `TcpCommandCommunication.cs` 9 (our item 16 rewrite
   kept; the vendor's receive buffer change taken by hand, see below).
   `API.cs`, `Xvtr.cs` and `ValueConverters.cs` merged clean.
4. **A file we rewrote takes the vendor's change by hand.** 4.3.19 removed
   `client.ReceiveBufferSize = 1024` and read through a 16 KB
   `READ_BUFFER_SIZE`; our item 16 rewrite of `TcpCommandCommunication.cs` keeps
   its own read loop, so the constant and the reader's buffer were carried into
   it, and the vendor's other edits to a read loop that no longer exists here
   (a 250 ms drain, `Debug` to `Trace` on two socket errors) were not.
5. **Project files keep one Windows target.** 4.3.19 multi-targets
   `net462;net8.0-windows;net8.0`; this tree builds `net10.0-windows` only, and
   the plain `net8.0` target and its conditional item groups were not carried.
6. **Re-check every numbered item**, item 35's (a) to (l) by reading as well as
   by test, and item 36's search on the merged tree. Restore
   `MmcssPipelineScheduler.cs` to vendor stock (item 7).
7. **Build the app, not just FlexLib.** The public API changes that broke the
   app at 4.3.19: `Slice.AGCThreshold` became `uint` (4.3.19 clamps only above
   100, so the app clamps to 0 to 100 before the cast); `Meter.SourceIndex`
   became `uint` (the app keeps `int`, by an unchecked cast, so saved alarm
   selectors keep their values); `Slice.NRFLevel` was removed (NR Filter now has
   its switch and a window length).
8. **Run the tests that pin vendor behaviour** and read each failure as either
   our defect or the vendor's change. At 4.3.19 the vendor's changes were the
   licence item count (13 to 18), its own "Get SmartSDR+" wording and the
   field type of `_agc_threshold`, each taken; and the interlock `source=` list
   now read by FlexLib as its first token, which changed the stranded-Tune
   safety and was patched back to the 4.2.20 reading (item 38).
9. **Line counts** (`wc -l`): `Radio.cs` patched 4.2.20 = 16,023; pristine
   4.3.19 = 16,216; merged = 17,076. `Slice.cs` pristine 4.3.19 = 4,395;
   merged = 4,648.

## Upgrade procedure that worked for 4.2.18 → 4.2.20 (2026-08-03)

Rather than a fresh vendor copy + manual patch reapply, use git for a 3-way merge per changed file:
1. Branch off `main`; `git checkout track/flexlib-42 -- FlexLib_API/` to pull the already-patched 4.2.18 tree (never merge `main` INTO that branch — main carries the revert and silently deletes the drop).
2. For each vendor-changed file we also patched (find them by diffing pristine drops **with line endings normalized** — repo objects are LF, vendor zips are CRLF): `git merge-file ours base theirs` with base = pristine old vendor (commit `92385f88` for 4.2.18), ours = patched tree, theirs = new vendor file. 4.2.18→4.2.20 changed only `Radio.cs` (clean merge, zero conflicts) and `RXAudioStream.cs` (unpatched at that upgrade; now carries item 19 and MUST be merged, never blind-copied).
3. Re-check items 1–9 above (the version stamp and the VitaSocket patch included — the old "1–7" here predated both), restore `MmcssPipelineScheduler.cs` to vendor-stock, build, and verify `Radio.cs` line counts: 4.1.5 = 14,471; 4.2.18 patched = 15,212; 4.2.20 merged = 15,268 (`wc -l`, CRLF or LF both count the same).

Tip: After an upgrade, run a build and verify a remote connect; the wrapper logs the negotiated protocol so you can confirm TLS 1.2+.

## About older FlexLib v3
Legacy v3 folders have been removed to keep the repo/installer lean. The app builds against `FlexLib_API`.

## Installer size
The installer is larger than older JJ versions because the repo now includes multiple FlexLib versions, extra dependencies, and more binaries. Cleaning out unused legacy folders (e.g., old FlexLib versions) will reduce package size, but keep the current v4 FlexLib and required runtime files.

## Current modernization status (Nov 2025)
- **Native deps refreshed:** Opus 1.5.2 (libopus.dll) and PortAudio v19.7.0 (portaudio.dll) built for x86/x64 and staged under `bin/Release`, `bin/Release/x86`, `bin/Release/x64`.
- **Wrappers updated:** `P-Opus-master` and `PortAudioSharp-src-0.19.3` converted to SDK-style projects targeting `net48;net8.0-windows` with x86/x64 platforms.
- **Main app migration in progress:** `JJFlexRadio.vbproj` converted to SDK-style `net48;net8.0-windows`, WinForms, x86/x64. Post-build installer runs only for `Release|x86|net48` to preserve legacy packaging while we modernize.
- **Known warnings:** net8 builds of FlexLib/UiWpfFramework emit reference-unification warnings (WindowsDesktop ref packs) but build completes.
- **Radios library trimmed to Flex-only:** `AllRadios.RigTable` now exposes Flex entries only (`FlexRadio : FlexBase`), discovery uses FlexLib `API.RadioAdded` directly in AllRadios (no more Kenwood/Icom/Elecraft stubs). Build passes with the flex-only surface.
- **Rig selector:** Flex-only entries; Remote/Login (SmartLink) re-enabled and call the existing FlexBase SmartLink flow. If SmartLink needs further hardening, disable again and note here.

## Next steps
- Update installer/packaging to include both x86 and x64 payloads (arch-detect or dual installers).
- Ensure net8 builds copy the correct arch-specific native DLLs into output/publish.
- Consider dropping net48 targeting once net8 is verified end-to-end.
- Re-introduce SmartLink/manual entry UI on top of FlexBase if remote WAN access is required.
