using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;
using System.Diagnostics;
using Radios.StationConnect;

namespace Radios
{
    // ══════════════════════════════════════════════════════════════════════
    // Station-first connect (Sprint 45 Track G; #563, #574, #577, #578, #579,
    // #587, #588, #590).
    //
    // This file is the seam between FlexLib and the Radios.StationConnect
    // layer: the observation feeds the handlers call, the production
    // IStationPort, the attempt lifecycle, the phased connect that replaced
    // GetProfileInfo's body, and the deferred disconnect-time create. Every
    // RULE lives in Radios.StationConnect or ProfileStewardship, where a test
    // reaches it without a radio; everything here is wire.
    //
    // THE RULING THAT SHAPES IT (Noel, 2026-09-21, #590): only the declared
    // owner's connection restores a station. Anyone else connecting writes
    // nothing shared, regardless of the roster. A guest gets client-local
    // receive resources and touches no shared state. The one guest path that
    // remains is UseMyTransmitAudio, which is a different mechanism.
    // ══════════════════════════════════════════════════════════════════════
    public partial class FlexBase
    {
        // ------------------------------------------------------------------
        // Observation infrastructure, one set per FlexBase, reset per attempt
        // ------------------------------------------------------------------

        private readonly IStationClock _stationClock = MonotonicStationClock.Instance;
        private RosterTracker _rosterTracker;
        private StationTracker _stationTracker;
        private ProfileEvidenceLog _profileEvidence;
        private ConnectionAttempt _stationAttempt;
        private readonly object _stationAttemptLock = new object();

        /// <summary>
        /// The binding the CURRENT radio object's handlers were wired with.
        /// Every feed below stamps its observation with the binding's
        /// generation, captured at wiring, never with whatever attempt is
        /// current when the callback runs. A previous radio object keeps its
        /// own binding on its own, dead attempt; discovery may go on raising
        /// events on it forever and every tracker rejects them.
        /// </summary>
        private ObservationBinding _stationBinding;

        /// <summary>The result of the last station establishment on this
        /// connection, or null before one has run. Read by the post-station
        /// phase, the deferred create and the connect briefing.</summary>
        public StationResult LastStationResult { get; private set; }

        /// <summary>The armed disconnect-time create (#578), or null.</summary>
        private PendingGlobalCreation _pendingGlobalCreation;

        private RosterTracker RosterTracker => _rosterTracker ??= new RosterTracker(_stationClock);
        private StationTracker StationTracker => _stationTracker ??= new StationTracker(_stationClock);
        private ProfileEvidenceLog ProfileEvidence => _profileEvidence ??= new ProfileEvidenceLog(_stationClock);

        /// <summary>The current attempt, or a cancelled placeholder when no
        /// connection has begun. Never null.</summary>
        internal ConnectionAttempt StationAttempt
        {
            get
            {
                lock (_stationAttemptLock)
                {
                    if (_stationAttempt == null)
                    {
                        _stationAttempt = new ConnectionAttempt("");
                        _stationAttempt.Cancel("no connection has begun");
                    }
                    return _stationAttempt;
                }
            }
        }

        private int AttemptGen => StationAttempt.Generation;

        /// <summary>
        /// The binding for <paramref name="radio"/>: the current one when it
        /// is for that object, else a fresh one on the current attempt. Used
        /// at handler wiring; the wired closures hold the binding.
        /// </summary>
        internal ObservationBinding BindingFor(Radio radio)
        {
            var b = _stationBinding;
            if (b != null && b.IsFor(radio)) return b;
            b = new ObservationBinding(radio, StationAttempt);
            _stationBinding = b;
            return b;
        }

        /// <summary>True when <paramref name="binding"/> is the one the
        /// current handlers were wired with. A closure holding any other
        /// binding belongs to a subscription we have replaced or left; its
        /// callback is dropped whole — feed AND legacy state — not just
        /// filtered by generation at the feed.</summary>
        private bool IsCurrentBinding(ObservationBinding binding) => ReferenceEquals(_stationBinding, binding);

        /// <summary>
        /// Begin a connection attempt: mint the generation every observation
        /// of this connection is stamped with, and empty the trackers so the
        /// previous connection's roster, slices and profile facts cannot
        /// complete a wait on this one. Called BEFORE the FlexLib handlers are
        /// wired and before Connect(), so observation is subscribed before any
        /// command is sent (design step 1).
        /// </summary>
        /// <remarks>
        /// The binding is IMMUTABLE and minted here, once per attempt. When
        /// the handlers are already wired on this same radio object (a
        /// retry), the old closures are unwired and new ones wired with the
        /// new binding; a callback that started under the old subscription
        /// still holds the old binding and stamps the old generation, which
        /// every tracker rejects. Until Track G3 the same binding was
        /// re-pointed at the new attempt instead, and a callback in flight
        /// across that re-point read the NEW generation (Track G2 re-review,
        /// section 1 step 1). A different radio object keeps its old binding
        /// on its dead attempt; its closures are also unwired, since we have
        /// left it.
        /// </remarks>
        internal void BeginStationAttempt(Radio radio, string why)
        {
            string serial = radio?.Serial ?? "";
            ConnectionAttempt previous;
            ConnectionAttempt fresh = new ConnectionAttempt(serial);
            lock (_stationAttemptLock)
            {
                previous = _stationAttempt;
                _stationAttempt = fresh;
            }
            previous?.Cancel("superseded by " + fresh + " (" + why + ")");

            _stationBinding = new ObservationBinding(radio, fresh);
            var wiring = _stationWiring;
            if (wiring != null && wiring.IsFor(radio))
            {
                // A retry on the same object: the subscriptions must report
                // for the new attempt, so they are replaced, not re-pointed.
                WireStationHandlers(radio);
            }

            RosterTracker.Reset(fresh.Generation);
            StationTracker.Reset(fresh.Generation);
            ProfileEvidence.Reset(fresh.Generation);
            SeedRosterFrom(radio, fresh.Generation);
            _pendingGlobalCreation = null;
            LastStationResult = null;
            LastPostStationResult = null;
            _pendingAssessmentOwed = false;

            // Anything the trackers publish wakes whoever is waiting.
            RosterTracker.Changed -= StationEvidenceChanged;
            StationTracker.Changed -= StationEvidenceChanged;
            ProfileEvidence.Changed -= StationEvidenceChanged;
            RosterTracker.Changed += StationEvidenceChanged;
            StationTracker.Changed += StationEvidenceChanged;
            ProfileEvidence.Changed += StationEvidenceChanged;

            Tracing.TraceLine("StationConnect: " + fresh + " begins (" + why + "); observation subscribed before any command",
                TraceLevel.Info);
        }

        /// <summary>
        /// Record that FlexLib is about to send its OWN
        /// <c>profile global info</c>. <c>Radio.Connect</c> calls
        /// <c>GetProfileLists()</c> from <c>InitializeCommandConnection</c>
        /// and tells nobody, so until 2026-10-20 its answer was classed as the
        /// radio's own list and, arriving late, could have confirmed a global
        /// load that was still restoring slices (#639, repair round two;
        /// Codex's round-one re-verify). Called immediately before every live
        /// call to the vendor's Connect, after <see cref="BeginStationAttempt"/>
        /// has reset the evidence, so the answer cannot arrive ahead of the
        /// record. Vendored FlexLib is not edited for this
        /// (<c>memory/feedback_no_vendor_derivative_commits.md</c>).
        /// </summary>
        private void NoteFlexLibConnectTimeProfileAsk(string why)
        {
            int gen = StationAttempt.Generation;
            ProfileEvidence.FlexLibConnectInventoryAsked(gen);
            Tracing.TraceLine("StationConnect: " + why + " — FlexLib's own connect-time 'profile global info' is about to go out (attempt "
                + gen + "); the next global list the radio reports is taken as its answer, not as the radio's own", TraceLevel.Info);
        }

        private void StationEvidenceChanged()
        {
            StationAttempt.Signal();
            ConsiderOwnerProfileLoadOffer();
        }

        // ------------------------------------------------------------------
        // The station handler wiring: one set of closures per attempt
        // ------------------------------------------------------------------

        /// <summary>The delegates wired on one radio object for one binding,
        /// kept so they can be unwired. FlexLib never unwires them itself.</summary>
        private sealed class StationHandlerWiring
        {
            public readonly Radio Radio;
            public readonly ObservationBinding Binding;
            public PropertyChangedEventHandler RadioProperty;
            public Radio.GUIClientAddedEventHandler ClientAdded;
            public Radio.GUIClientUpdatedEventHandler ClientUpdated;
            public Radio.GUIClientRemovedEventHandler ClientRemoved;
            public Radio.SliceAddedEventHandler SliceAdded;
            public Radio.SliceRemovedEventHandler SliceRemoved;
            public Radio.PanadapterAddedEventHandler PanadapterAdded;
            public Radio.PanadapterRemovedEventHandler PanadapterRemoved;

            public StationHandlerWiring(Radio radio, ObservationBinding binding) { Radio = radio; Binding = binding; }

            public bool IsFor(Radio radio) => ReferenceEquals(Radio, radio);

            public void Unwire()
            {
                Radio.PropertyChanged -= RadioProperty;
                Radio.GUIClientAdded -= ClientAdded;
                Radio.GUIClientUpdated -= ClientUpdated;
                Radio.GUIClientRemoved -= ClientRemoved;
                Radio.SliceAdded -= SliceAdded;
                Radio.SliceRemoved -= SliceRemoved;
                Radio.PanadapterAdded -= PanadapterAdded;
                Radio.PanadapterRemoved -= PanadapterRemoved;
            }
        }

        private StationHandlerWiring _stationWiring;

        /// <summary>How many station wirings are live on the current radio
        /// object: 1 after wiring, 0 before. For the lifecycle tests.</summary>
        internal int StationWiringCount => _stationWiring == null ? 0 : 1;

        /// <summary>
        /// Wire the station-observation handlers on <paramref name="radio"/>
        /// with closures over the CURRENT binding, unwiring whatever was
        /// wired before (on this object or on one we have left). Each closure
        /// drops its callback whole when its binding is no longer current, so
        /// a subscription we have replaced cannot mutate legacy state either
        /// (Track G2 re-review, step 1: "the handler bodies also still mutate
        /// legacy state before/after the generation-filtered feeds").
        /// </summary>
        internal void WireStationHandlers(Radio radio)
        {
            if (radio == null) return;
            var previous = _stationWiring;
            if (previous != null)
            {
                previous.Unwire();
                Tracing.TraceLine("StationConnect: unwired the station handlers of " + previous.Binding
                    + (previous.IsFor(radio) ? " (same radio object; rewiring for the new attempt)" : " (a radio object we have left)"),
                    TraceLevel.Info);
            }
            var binding = BindingFor(radio);
            var w = new StationHandlerWiring(radio, binding);
            w.RadioProperty = (s, e) =>
            {
                // FlexLib raises this one change holding its list of traced commands,
                // which every traced command takes to be written, a tune off too: no
                // wait on the log for the line either road writes (#1486).
                using var nothingWaitsOnTheLog = e.PropertyName == nameof(Radio.TelnetTraceOutput)
                    ? Tracing.DeferLinesOnThisThread() : default;
                if (IsCurrentBinding(binding)) radioPropertyChangedHandler(s, e, binding); else DropStaleCallback(binding, "PropertyChanged " + e.PropertyName);
            };
            w.ClientAdded = c => { if (IsCurrentBinding(binding)) guiClientAdded(c, binding); else DropStaleCallback(binding, "GUIClientAdded"); };
            w.ClientUpdated = c => { if (IsCurrentBinding(binding)) guiClientUpdated(c, binding); else DropStaleCallback(binding, "GUIClientUpdated"); };
            w.ClientRemoved = c => { if (IsCurrentBinding(binding)) guiClientRemoved(c, binding); else DropStaleCallback(binding, "GUIClientRemoved"); };
            w.SliceAdded = slc => { if (IsCurrentBinding(binding)) sliceAdded(slc, binding); else DropStaleCallback(binding, "SliceAdded"); };
            w.SliceRemoved = slc => { if (IsCurrentBinding(binding)) sliceRemoved(slc, binding); else DropStaleCallback(binding, "SliceRemoved"); };
            w.PanadapterAdded = (pan, fall) => { if (IsCurrentBinding(binding)) panadapterAdded(pan, fall, binding); else DropStaleCallback(binding, "PanadapterAdded"); };
            w.PanadapterRemoved = pan => { if (IsCurrentBinding(binding)) panAdapterRemoved(pan, binding); else DropStaleCallback(binding, "PanadapterRemoved"); };
            radio.PropertyChanged += w.RadioProperty;
            radio.GUIClientAdded += w.ClientAdded;
            radio.GUIClientUpdated += w.ClientUpdated;
            radio.GUIClientRemoved += w.ClientRemoved;
            radio.SliceAdded += w.SliceAdded;
            radio.SliceRemoved += w.SliceRemoved;
            radio.PanadapterAdded += w.PanadapterAdded;
            radio.PanadapterRemoved += w.PanadapterRemoved;
            _stationWiring = w;
            Tracing.TraceLine("StationConnect: station handlers wired through " + binding, TraceLevel.Info);
        }

        /// <summary>
        /// Let go of the station wiring on <paramref name="radio"/>, when the
        /// current wiring is on that object. Called at the end of a clean
        /// <see cref="Disconnect"/>, once the object has reported itself
        /// disconnected and the attempt is cancelled: every callback the
        /// closures could still carry is one the trackers reject, but FlexLib
        /// never unwires them itself and discovery keeps raising on the object
        /// it built, so a subscription with nothing left to say is taken off
        /// rather than left dropping callbacks until the next Connect replaces
        /// it. Wiring on a different object is left alone — the next
        /// <see cref="WireStationHandlers"/> unwires it, as it always did.
        /// The producer seam on the same object is let go of beside this, by
        /// <c>unwireProducerHandlers</c>.
        /// </summary>
        internal void UnwireStationHandlers(Radio radio)
        {
            var w = _stationWiring;
            if (w == null || radio == null || !w.IsFor(radio)) return;
            w.Unwire();
            _stationWiring = null;
            Tracing.TraceLine("StationConnect: unwired the station handlers of " + w.Binding + " (the connection ended)", TraceLevel.Info);
        }

        private int _staleCallbacksDropped;

        /// <summary>Stale callbacks dropped whole this process, for the tests.</summary>
        internal int StaleCallbacksDropped => Volatile.Read(ref _staleCallbacksDropped);

        private void DropStaleCallback(ObservationBinding binding, string what)
        {
            Interlocked.Increment(ref _staleCallbacksDropped);
            Tracing.TraceLine("StationConnect: dropped " + what + " from " + binding + " — not the current subscription", TraceLevel.Verbose);
        }

        // ------------------------------------------------------------------
        // Case 3 of the 2026-09-22 ruling: offer the load when they leave
        // ------------------------------------------------------------------

        /// <summary>
        /// Raised, at most once per connection, when the other operator whose
        /// presence stopped the owner's profile load has left according to
        /// the radio's own status, and the owner's load could now be sent.
        /// The UI shows a dialog; nothing loads without a yes, and the yes
        /// carries the <see cref="OwnerLoadOffer"/> back so a consent given
        /// on one connection cannot be applied to the next.
        /// </summary>
        public event Action<OwnerLoadOffer> OwnerProfileLoadOffered;

        private int _ownerLoadOfferedForAttempt = -1;

        /// <summary>
        /// Checked on every tracker change AND when a station result is
        /// published (Track G3): a leave that arrived during the run, with no
        /// further evidence after it, used to be missed because
        /// LastStationResult was assigned only after the run returned. The
        /// once-per-attempt flag is a compare-and-swap, since this runs from
        /// the receive thread and the command thread alike.
        /// </summary>
        private void ConsiderOwnerProfileLoadOffer()
        {
            var last = LastStationResult;
            if (last == null || !last.OwnerRefusedForCompany || last.LoadSent) return;
            var attempt = StationAttempt;
            if (!attempt.IsLive || attempt.Generation != last.AttemptGeneration) return;
            int gen = attempt.Generation;
            int already = Volatile.Read(ref _ownerLoadOfferedForAttempt);
            if (already == gen) return;
            if (RosterJudgementForAutomaticWrite().Verdict != RosterVerdict.OnlyUs) return;
            var facts = ReadStationPolicyFacts();
            if (StationCoordinator.AutomaticStewardshipRefusal(facts) != null) return;
            // Exactly one caller wins the offer for this attempt.
            if (Interlocked.CompareExchange(ref _ownerLoadOfferedForAttempt, gen, already) != already) return;
            var offer = new OwnerLoadOffer(gen, facts.Serial);
            Tracing.TraceLine("StationConnect: the other operator has left (radio status); offering the owner's profile load (" + offer
                + "). Never automatic (ruled 2026-09-22).", TraceLevel.Info);
            try { OwnerProfileLoadOffered?.Invoke(offer); }
            catch (Exception ex) { Tracing.TraceLine("StationConnect: the load offer handler threw: " + ex.Message, TraceLevel.Error); }
        }

        /// <summary>
        /// The operator answered yes to <paramref name="offer"/>. Runs the
        /// global load as its own operation, with the connect's recheck
        /// inside the dispatched delegate, judged by the completion policy
        /// and never topped up — and never with an allocator fallback. An
        /// offer made on an earlier connection attempt is refused: the
        /// consent belonged to that connection. Blocks for up to the station
        /// phase; call it off the UI thread. Returns the outcome and speaks it.
        /// </summary>
        public StationResult LoadOwnerGlobalProfileOnRequest(OwnerLoadOffer offer)
        {
            var attempt = StationAttempt;
            if (!attempt.IsLive || theRadio == null) return null;
            if (offer == null || offer.AttemptGeneration != attempt.Generation)
            {
                var stale = new StationResult
                {
                    AttemptGeneration = attempt.Generation,
                    Outcome = StationOutcome.Cancelled,
                    Route = GlobalRoute.Refused,
                    Reason = "the offer belonged to an earlier connection (" + (offer?.ToString() ?? "no offer")
                        + "; this is " + attempt + "); nothing sent",
                };
                Tracing.TraceLine("StationConnect: requested load refused — " + stale.Reason, TraceLevel.Warning);
                if (!SuppressSpeech)
                {
                    ConnectBriefing.Current.Note(new ConnectFact(
                        ConnectFactKind.ProfileStewardship, Lexicon.Get("settings.profile_station.requested.not_sent"),
                        Lexicon.Get("settings.profile_station.requested.not_sent"),
                        VerbosityLevel.Terse, Speech.SpeechSubject.ProfileStationOutcome, alarm: false));
                }
                return stale;
            }
            var previous = LastStationResult;
            var operation = attempt.BeginOperation("operator-requested global load");
            StationResult result;
            using (var waiter = new EventStationWaiter(attempt))
            {
                var coordinator = new StationCoordinator(
                    new FlexStationPort(this), RosterTracker, StationTracker, ProfileEvidence,
                    StationPolicies.Current, _stationClock, operation, StationDeadlines.Default(), waiter, previous);
                result = coordinator.RunOperatorRequestedLoad();
            }
            LastStationResult = result;
            ConsiderOwnerProfileLoadOffer();       // at publication too (Track G3)
            if (!SuppressSpeech)
            {
                // FOR NOEL'S PROSE REVIEW: settings.profile_station.requested.*
                string key = result.Outcome == StationOutcome.RestoredConfirmed ? "settings.profile_station.requested.loaded"
                    : result.LoadSent ? "settings.profile_station.requested.sent_unconfirmed"
                    : "settings.profile_station.requested.not_sent";
                ConnectBriefing.Current.Note(new ConnectFact(
                    ConnectFactKind.ProfileStewardship, Lexicon.Get(key), Lexicon.Get(key),
                    VerbosityLevel.Terse, Speech.SpeechSubject.ProfileStationOutcome, alarm: false));
            }
            if (result.StationEstablished) RecordOwnStationLayout("operator-requested load");
            return result;
        }

        /// <summary>
        /// Begin the teardown operation on the current attempt, if one is
        /// live and the teardown has not begun: ends every earlier operation
        /// (their queued work refuses) and keeps the attempt live for the
        /// teardown's own bounded work. Idempotent.
        /// </summary>
        internal void BeginTeardownOperation(string why)
        {
            var attempt = StationAttempt;
            if (!attempt.IsLive) return;
            var current = attempt.CurrentOperation;
            if (current != null && current.IsLive && current.Why.StartsWith("teardown", StringComparison.Ordinal)) return;
            var op = attempt.BeginOperation("teardown: " + why);
            Tracing.TraceLine("StationConnect: " + op + " — earlier operations' queued work now refuses", TraceLevel.Info);
        }

        /// <summary>Invalidate the current attempt. Idempotent.</summary>
        private void CancelStationAttempt(string why)
        {
            ConnectionAttempt current;
            lock (_stationAttemptLock) current = _stationAttempt;
            if (current != null && current.IsLive)
            {
                current.Cancel(why);
                Tracing.TraceLine("StationConnect: " + current, TraceLevel.Info);
            }
        }

        // ------------------------------------------------------------------
        // Feeds from the FlexLib handlers (called from the receive thread)
        // ------------------------------------------------------------------

        private static RosterEntry RosterEntryFrom(GUIClient c) =>
            new RosterEntry(c.ClientHandle, c.ClientID, c.IsThisClient, c.Station, c.Program);

        // Every feed takes the BINDING its handler was wired with and stamps
        // the observation with that binding's generation. None of them reads
        // the current attempt: a callback from a radio object we have left is
        // stamped with the attempt it was wired for, and rejected.

        private void ObserveClientAdded(ObservationBinding binding, GUIClient client, bool isMine)
        {
            int gen = binding.Generation;
            RosterTracker.ClientAdded(RosterEntryFrom(client), gen);
            if (isMine) RosterTracker.OwnHandleEstablished(client.ClientHandle, gen);
        }

        private void ObserveClientUpdated(ObservationBinding binding, GUIClient client) =>
            RosterTracker.ClientUpdated(RosterEntryFrom(client), binding.Generation);

        /// <summary>
        /// A removal, with its ORIGIN. FlexLib raises GUIClientRemoved from
        /// two places that mean different things, and it tells them apart by
        /// accident of its own locking: the discovery-driven sweep in
        /// <c>Radio.UpdateGuiClientsList</c> (and the disconnect-time wipe)
        /// raise the event while still HOLDING <c>GuiClientsLockObj</c>; the
        /// TCP-status path, <c>Radio.RemoveGUIClient</c> for a
        /// <c>client ... disconnected</c> line, releases the lock first.
        /// <see cref="Monitor.IsEntered"/> on the raising thread is therefore
        /// a true origin discriminator, with no vendor edit. Pinned by
        /// RosterProvenanceTests against the vendored code.
        /// </summary>
        private void ObserveClientRemoved(ObservationBinding binding, GUIClient client)
        {
            var origin = binding.Radio is Radio r && System.Threading.Monitor.IsEntered(r.GuiClientsLockObj)
                ? RosterRemovalOrigin.Discovery
                : RosterRemovalOrigin.RadioStatus;
            RosterTracker.ClientRemoved(client.ClientHandle, binding.Generation, origin);
        }

        /// <summary>
        /// Import the clients the vendor object already lists at attachment,
        /// under its own lock, so a client that was on the radio before we
        /// wired our handlers is in the roster from the first snapshot.
        /// </summary>
        private void SeedRosterFrom(Radio radio, int generation)
        {
            if (radio == null) return;
            List<RosterEntry> present;
            lock (radio.GuiClientsLockObj)
            {
                present = radio.GuiClients.Select(RosterEntryFrom).ToList();
            }
            if (present.Count > 0)
            {
                RosterTracker.Seed(present, generation);
                Tracing.TraceLine("StationConnect: roster seeded with " + present.Count
                    + " client(s) already listed at attachment: " + string.Join(", ", present), TraceLevel.Info);
            }
        }

        private void ObserveOwnSliceAdded(ObservationBinding binding, Slice slc) =>
            StationTracker.OwnSliceAdded(slc.Index, slc.Letter, slc.ClientHandle, slc.PanadapterStreamID, binding.Generation);

        private void ObserveOwnSliceRemoved(ObservationBinding binding, Slice slc) =>
            StationTracker.OwnSliceRemoved(slc.Index, binding.Generation);

        /// <summary>
        /// A radio-reported FIELD on one of our slices: the frequency when
        /// the notification was for Freq, the mode when it was for DemodMode,
        /// never both from one notification. A local setter's echo (inside an
        /// OwnProfileWrite scope) is not fed. Until Track G3 this snapshotted
        /// both fields on either notification, so a radio-reported mode
        /// change "confirmed" a frequency that had only been assigned
        /// locally (Track G2 re-review, section 5).
        /// </summary>
        private void ObserveOwnSliceReported(ObservationBinding binding, Slice slc, string propertyName)
        {
            if (ProvenanceNow() != ObservationProvenance.RadioReported) return;
            switch (propertyName)
            {
                case "Freq":
                    StationTracker.OwnSliceFrequencyReported(slc.Index, (long)LibFreqtoLong(slc.Freq), binding.Generation);
                    break;
                case "DemodMode":
                    StationTracker.OwnSliceModeReported(slc.Index, slc.DemodMode, binding.Generation);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // The reply-bearing send: the acknowledgment FlexLib's setters discard
        // ------------------------------------------------------------------

        /// <summary>
        /// Send one command through FlexLib's public reply-bearing path and
        /// deliver the radio's reply to <paramref name="onReply"/> on the
        /// receive thread. Returns null when the command went out, else why
        /// it did not. This is the ONLY honest success signal for a
        /// confirmable command: the vendor's setters assign their cache
        /// first, discard the success reply, and skip the status that
        /// repeats the cached value, so once our own echo is filtered no
        /// ordinary success reaches PropertyChanged at all (Track G2
        /// re-review, section 5; <see cref="CommandReply"/>). Bypassing the
        /// setter also leaves the cache honest: a CHANGED value's status
        /// differs from it and is raised as a genuine radio report.
        /// </summary>
        private static string SendRadioCommandWithReply(Radio radio, string command, Action<CommandReply> onReply) =>
            SendRadioCommandWithReplyAs(radio, command, onReply, checksOwn: false, out _);

        /// <summary>
        /// <see cref="SendRadioCommandWithReply"/>, for the writers that need one
        /// thing more of it: the three that keep a record of a power that may be on
        /// the radio.
        /// </summary>
        /// <param name="checksOwn">
        /// An Audio Check's own write, sent under its claim's authority (Sprint 49's
        /// merge into main; <c>SendOrdinaryPowerWrite</c>): recorded, not noticed. The
        /// claim already learned the value at the setter, and the noticed send's hold
        /// does not read the authority the question at the bytes reads, so it refused
        /// the check's own power before any byte.
        /// </param>
        /// <param name="mayHaveGone">
        /// Beside the reason, whether the command may still have reached the radio:
        /// false when it was refused before any byte, true when sending THREW. A
        /// throw does not prove that no byte went, so a writer that keeps a record
        /// of what may be on the radio (the power writes) keeps it then. Every
        /// other caller reads only the reason, as before.
        /// </param>
        private static string SendRadioCommandWithReplyAs(Radio radio, string command, Action<CommandReply> onReply, bool checksOwn,
            out bool mayHaveGone)
        {
            mayHaveGone = false;
            if (radio == null) return "no radio";
            if (string.IsNullOrWhiteSpace(command)) return "empty command";
            if (!radio.Connected) return "the radio's command transport is not connected";
            int seq;
            try
            {
                // A power route (#1444, repairs three and four): a raw power, profile
                // or drive command breaks a check's power claim as it is sent,
                // noticed from the very string sent.
                ReplyHandler handler = (s, code, text) =>
                {
                    try { onReply?.Invoke(new CommandReply(command, code, text)); }
                    catch (Exception ex)
                    {
                        Tracing.TraceLine("StationConnect: reply handler for '" + command + "' threw: " + ex.Message, TraceLevel.Error);
                    }
                };
                seq = checksOwn
                    ? SendReplyCommandRecorded(radio, handler, command, "an Audio Check's own power write")
                    : SendReplyCommandNoticed(radio, handler, command, "a raw command with its reply");
            }
            catch (Exception ex)
            {
                mayHaveGone = true;
                return "sending '" + command + "' threw: " + ex.Message;
            }
            // FlexLib returns 0 without sending when its transport is down; so
            // does the noticed send when an Audio Check's hold refuses a power or
            // route command (#1444, repair round eight).
            if (seq != 0) return null;
            return radio.Connected && CheckHoldingTransmitterWhyOn(radio, null) is { } held
                && CheckPowerClaim.PowerRoute.Classify(command) != null
                ? "an Audio Check holds the transmitter (" + held + ")"
                : "the radio's command transport refused the send";
        }

        /// <summary>The <c>profile ... load</c> command for a type, as
        /// FlexLib's own setter would send it (the asterisk the radio marks
        /// a current profile with is stripped, as the setter strips it).</summary>
        private static string ProfileLoadCommand(ProfileTypes type, string name)
        {
            string clean = (name ?? "").Replace("*", "");
            switch (type)
            {
                case ProfileTypes.global: return "profile global load \"" + clean + "\"";
                case ProfileTypes.tx: return "profile tx load \"" + clean + "\"";
                case ProfileTypes.mic: return "profile mic load \"" + clean + "\"";
                default: return null;
            }
        }

        /// <summary>
        /// Record the owner's station — every own slice's letter, frequency,
        /// mode and mute, in slice order — beside the radio's config, when the
        /// radio is declared ours. Read back by case 2 of the 2026-09-22 ruling
        /// on a later connect that finds company. Skips the write when
        /// unchanged.
        /// </summary>
        /// <remarks>
        /// Mute and the slice letter were added 2026-10-18 (#762). Mute is the
        /// one setting an operator cannot read without changing it, so it is
        /// exactly the one where a logged value replaces a destructive read —
        /// every mute reading in the 2026-10-17 autosave investigation had to
        /// come from Noel toggling a slice and listening, while the frequency
        /// and mode halves were already machine-recorded to the hertz. It also
        /// has to be here before #499's put-back can be trusted: a copy that
        /// omits mute restores a station with the wrong slices audible, which
        /// on a two-SCU radio is not cosmetic.
        /// </remarks>
        private void RecordOwnStationLayout(string why)
        {
            var radio = theRadio;
            var serial = radio?.Serial;
            if (string.IsNullOrEmpty(serial)) return;
            if (RadioConfig.OwnershipOf(serial) != RadioOwnership.Mine) return;
            var layout = new StationLayout { ProfileName = radio.ProfileGlobalSelection ?? "" };
            lock (mySlices)
            {
                foreach (var s in mySlices.OrderBy(x => x.Index))
                {
                    long hz = (long)LibFreqtoLong(s.Freq);
                    if (hz <= 0) continue;
                    layout.Slices.Add(new SliceLayoutEntry(
                        hz,
                        s.DemodMode ?? "",
                        s.Letter ?? "",
                        // The operator's own mute, not one a check or take is
                        // holding for the moment (Unified takes, round two).
                        MutedForLayout(s) ? SliceMuteState.Muted : SliceMuteState.Unmuted));
                }
            }
            if (layout.IsEmpty) return;
            RadioConfig.RecordStationLayout(serial, layout);
            Tracing.TraceLine("StationConnect: own station layout recorded (" + why + "): " + layout, TraceLevel.Info);
        }

        private void ObserveOwnPanadapterAdded(ObservationBinding binding, Panadapter pan) =>
            StationTracker.OwnPanadapterAdded(pan.StreamID, binding.Generation);

        private void ObserveOwnPanadapterRemoved(ObservationBinding binding, Panadapter pan) =>
            StationTracker.OwnPanadapterRemoved(pan.StreamID, binding.Generation);

        /// <summary>
        /// Set on the thread that is inside one of OUR profile writes, so a
        /// PropertyChanged raised synchronously by the setter reads as a local
        /// echo and not as the radio answering. FlexLib's receive thread never
        /// carries it, so anything arriving there is radio-reported.
        /// </summary>
        [ThreadStatic] private static int _ownProfileWriteDepth;

        private static ObservationProvenance ProvenanceNow() =>
            _ownProfileWriteDepth > 0 ? ObservationProvenance.LocalEcho : ObservationProvenance.RadioReported;

        private sealed class OwnProfileWriteScope : IDisposable
        {
            public OwnProfileWriteScope() { _ownProfileWriteDepth++; }
            public void Dispose() { _ownProfileWriteDepth--; }
        }

        private static IDisposable OwnProfileWrite() => new OwnProfileWriteScope();

        /// <summary>The radio property names that make up the transmit chain
        /// the live-audio snapshot captures. A radio-reported change to any
        /// of them advances the chain generation.</summary>
        // The names are FlexLib's PropertyChanged names, pinned by
        // LiveAudioPathTests against the vendored transmit parser. Until
        // Track G3 the last two read "SBMonitorGain" and "SBMonitorPan",
        // which FlexLib never raises (it raises TXSBMonitorGain and
        // TXSBMonitorPan), so a monitor change never advanced the chain.
        private static readonly HashSet<string> TxChainProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "MicLevel", "MicBoost", "MicBias", "MicInput", "CompanderOn", "CompanderLevel",
            "SpeechProcessorEnable", "SpeechProcessorLevel", "TXFilterLow", "TXFilterHigh",
            "TXMonitor", "TXSBMonitorGain", "TXSBMonitorPan", "TXEqEnabled",
        };

        /// <summary>Called from the radio property handler for the properties
        /// the station phase observes. Returns quickly; never blocks.</summary>
        private void ObserveRadioProfileProperty(ObservationBinding binding, Radio r, string propertyName)
        {
            if (!binding.IsFor(r)) return; // a radio object this binding was not wired on
            int gen = binding.Generation;
            var provenance = ProvenanceNow();
            switch (propertyName)
            {
                case "ProfileGlobalList":
                    ProfileEvidence.GlobalListObserved(r.ProfileGlobalList?.ToList(), provenance, gen);
                    break;
                case "ProfileGlobalSelection":
                    ProfileEvidence.GlobalSelectionObserved(r.ProfileGlobalSelection, provenance, gen);
                    break;
                case "ProfileTXSelection":
                    ProfileEvidence.SelectionObserved(ProfileTypes.tx, r.ProfileTXSelection, provenance, gen);
                    break;
                case "ProfileMICSelection":
                    ProfileEvidence.SelectionObserved(ProfileTypes.mic, r.ProfileMICSelection, provenance, gen);
                    break;
                case "ProfileAutoSave":
                    ProfileEvidence.AutosaveObserved(r.ProfileAutoSave, provenance, gen);
                    break;
                case "PersistenceLoaded":
                    if (r.PersistenceLoaded) ProfileEvidence.PersistenceLoadedObserved(gen);
                    break;
                default:
                    if (provenance == ObservationProvenance.RadioReported && TxChainProperties.Contains(propertyName))
                        ProfileEvidence.TxChainReported(gen, propertyName);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // The live roster verdict (#577), replacing the cached Boolean
        // ------------------------------------------------------------------

        /// <summary>
        /// What the current roster shows about company on this radio,
        /// recomputed from the live snapshot on every read. Membership and
        /// identity, never count alone; Unknown when our own handle is not
        /// established or not in the roster.
        /// </summary>
        public RosterVerdict OtherOperatorPresence => RosterGuard.Evaluate(RosterTracker.Snapshot()).Verdict;

        /// <summary>The verdict with its reason, for callers that speak it.</summary>
        internal RosterJudgement RosterJudgementNow() => RosterGuard.Evaluate(RosterTracker.Snapshot());

        /// <summary>The verdict the OWNER'S automatic shared write must obtain:
        /// the live roster plus the ruled owner authority policy.</summary>
        internal RosterJudgement RosterJudgementForAutomaticWrite() =>
            RosterGuard.ForAutomaticWrite(RosterTracker.Snapshot(), StationPolicies.Current.RosterAuthority);

        /// <summary>The verdict a GUEST'S shared write (the UseMyTransmitAudio
        /// route) must obtain: the same live roster under the guest's
        /// SEPARATE authority, Unknown in production until a bench
        /// establishes it (Track G3; see StationPolicies.GuestSharedWriteAuthority).</summary>
        internal RosterJudgement RosterJudgementForGuestSharedWrite() =>
            RosterGuard.ForAutomaticWrite(RosterTracker.Snapshot(), StationPolicies.Current.GuestSharedWriteAuthority);

        // Track G3's owner-gate helper for station-global operating writes
        // lived here and had exactly two callers, both of them the
        // shack-speaker mute. RULED by Noel
        // 2026-09-22 21:33 — "mute the shack speaker if you're going PC
        // audio, unmute it if you're not using it ... Why make it
        // complicated" — so the mute is not a shared write, follows nothing
        // but PC audio, and takes the plain hold guard at its three sites in
        // FlexBase.cs. TNF and the keyer restore keep their gate: it is
        // RunOwnerInitialization's, checked at the write by the
        // orchestrator's OwnerInitRefusalAtWrite.

        // ------------------------------------------------------------------
        // The production port
        // ------------------------------------------------------------------

        private sealed class FlexStationPort : IStationPort
        {
            private readonly FlexBase _rig;
            public FlexStationPort(FlexBase rig) { _rig = rig; }

            public StationPolicyFacts ReadPolicyFacts() => _rig.ReadStationPolicyFacts();

            public ProfileSituation ReadGlobalSituation(int timeoutMs)
            {
                if (_rig.theRadio == null) return null;
                return _rig.ReadProfileSituation(
                    _rig.WantedProfilesForThisRadio(), freshAsk: true,
                    freshTypes: new[] { ProfileTypes.global }, timeoutMs: timeoutMs);
            }

            public int CapacityRemaining() => _rig.theRadio?.PanadaptersRemaining ?? -1;

            public int LegacyFreshTarget() => _rig.initialFreeSlices;

            public void Dispatch(string name, Action work) => _rig.DispatchStationWork(name, work);

            public void SendGlobalLoad(string name, Action<CommandReply> onReply)
            {
                var radio = _rig.theRadio;
                // The same command the FlexLib setter sends, through the
                // reply-bearing path instead: the radio's acceptance or
                // rejection reaches the coordinator, and the vendor cache is
                // not pre-assigned, so the radio's own "profile global
                // current=" status is raised as a genuine report rather than
                // skipped as equal. Acceptance is not completion (bench B).
                string refusal = SendRadioCommandWithReply(radio, ProfileLoadCommand(ProfileTypes.global, name), onReply);
                if (refusal != null) onReply?.Invoke(new CommandReply(ProfileLoadCommand(ProfileTypes.global, name) ?? "", 0xFFFFFFFF, refusal));
            }

            public void RequestPanafall() => _rig.theRadio?.RequestPanafall();

            // The RX/TX capture around the client-local allocation ONLY (QB
            // Track J's identity rule, scoped as the review's section 8 asks):
            // captured when the allocation begins, restored when it ends,
            // only if the same objects are still members of the client's
            // list, never after a cancelled allocation, and never around a
            // restore — a restored layout is not something to replay a
            // pre-restore selection over.
            private Slice _capturedRx;
            private Slice _capturedTx;

            public void BeginClientLocalAllocation()
            {
                _capturedRx = _rig.VFOToSlice(_rig.RXVFO);
                _capturedTx = _rig.VFOToSlice(_rig.TXVFO);
            }

            public void EndClientLocalAllocation(AllocationResult allocation)
            {
                var rx = _capturedRx;
                var tx = _capturedTx;
                _capturedRx = null;
                _capturedTx = null;
                if (rx == null && tx == null) return;
                List<object> current;
                lock (_rig.mySlices) current = _rig.mySlices.Cast<object>().ToList();
                var d = SliceIdentityRestore.Decide(rx, tx, current, allocation?.Stop == AllocationStop.Cancelled);
                Tracing.TraceLine("StationConnect: RX/TX identity after allocation — " + d.Reason, TraceLevel.Info);
                if (d.RestoreRx)
                {
                    _rig._RXVFO = d.RxPosition;
                    _rig.NoteReceiveSliceSelection("identity restored");
                    rx.Active = true;
                }
                if (d.RestoreTx)
                {
                    _rig._TXVFO = d.TxPosition;
                    _rig.DesignateTransmitSlice(tx, true, "the station's transmit slice restored");
                }
            }

            public StationLayout ReadOwnerSavedLayout()
            {
                var serial = _rig.theRadio?.Serial;
                return string.IsNullOrEmpty(serial) ? null : RadioConfig.StationLayoutOf(serial);
            }

            public string SetSliceFrequencyAndMode(int sliceIndex, long freqHz, string mode, Action<CommandReply> onReply)
            {
                var radio = _rig.theRadio;
                Slice target = null;
                lock (_rig.mySlices) target = _rig.mySlices.FirstOrDefault(x => x.Index == sliceIndex);
                if (target == null) return "slice " + sliceIndex + " is not one of ours";
                if (target.Lock) return "slice " + sliceIndex + " is locked";
                // The same commands Slice.DemodMode and Slice.Freq send,
                // through the reply-bearing path instead of the setters. The
                // setters assign their cache first and discard the success
                // reply (Slice.SetFreqReply returns on 0), and the vendor
                // then skips the status that repeats the cached value — so a
                // correctly tuned slice reported nothing through
                // PropertyChanged. Here the radio's reply is the
                // confirmation, and a changed value's status still differs
                // from the untouched cache and is raised as a real report.
                if (!string.IsNullOrEmpty(mode))
                {
                    string modeCmd = "slice set " + target.Index + " mode=" + mode.ToUpperInvariant();
                    string r = SendRadioCommandWithReply(radio, modeCmd, onReply);
                    if (r != null) return r;
                }
                double mhz = _rig.LongFreqToLibFreq((ulong)Math.Max(0, freqHz));
                string tune = "slice tune " + target.Index + " " + Flex.Util.StringHelper.DoubleToString(mhz, "f6");
                if (!target.AutoPan) tune += " autopan=0";
                return SendRadioCommandWithReply(radio, tune, onReply);
            }

            public InventoryObservation RequestGlobalInventory(int timeoutMs)
            {
                // The answer arrives as a status message the property handler
                // feeds into the evidence log. Only an observation the radio
                // made AFTER this ask is the answer; the list the session
                // already held is returned by nothing here. Until Track G3
                // this returned the cache whether or not the ask was answered,
                // so a timed-out fresh read could authorise a save on a stale
                // absence (Track G2 re-review, step 11).
                long seqBefore = _rig.ProfileEvidence.Sequence;
                _rig.ReadRadioProfileList(ProfileTypes.global, Math.Max(0, timeoutMs));
                var inv = _rig.ProfileEvidence.Snapshot().GlobalList;
                if (inv == null || inv.Provenance != ObservationProvenance.RadioReported || inv.Sequence <= seqBefore) return null;
                return inv;
            }

            public void SaveGlobalProfile(string name)
            {
                var radio = _rig.theRadio;
                if (radio == null) return;
                using (OwnProfileWrite()) radio.SaveGlobalProfile(name);
            }

            public void Trace(string line, bool isError = false) =>
                Tracing.TraceLine(line, isError ? TraceLevel.Error : TraceLevel.Info);
        }

        private StationPolicyFacts ReadStationPolicyFacts()
        {
            var radio = theRadio;
            var serial = radio?.Serial ?? "";
            var facts = new StationPolicyFacts
            {
                Connected = radio != null && IsConnected,
                HoldArmed = ChangeNothingActive,
                Serial = serial,
            };
            if (!string.IsNullOrEmpty(serial))
            {
                facts.Ownership = RadioConfig.OwnershipOf(serial);
                facts.Intent = RadioConfig.ProfileIntentOf(serial);
                var wanted = WantedProfilesForThisRadio();
                facts.WantedGlobal = wanted.TryGetValue(ProfileTypes.global, out var g) ? (g ?? "") : "";
                facts.WantedTx = wanted.TryGetValue(ProfileTypes.tx, out var t) ? (t ?? "") : "";
                facts.WantedMic = wanted.TryGetValue(ProfileTypes.mic, out var m) ? (m ?? "") : "";
                // The radio's own unsaved_changes_tx / _mic status, re-read
                // at every send: work in flight since planning is a veto.
                facts.UnsavedTx = UnsavedProfileChangesFor(ProfileTypes.tx);
                facts.UnsavedMic = UnsavedProfileChangesFor(ProfileTypes.mic);
            }
            return facts;
        }

        /// <summary>
        /// Run command-path work without ever waiting on a queue only the
        /// current thread can drain (design section 4). Before the command
        /// loop is up it runs inline, as the startup queue always did; on the
        /// command thread itself (the post-import entry) it runs inline; from
        /// any other thread while the loop runs, it is queued.
        /// </summary>
        private void DispatchStationWork(string name, Action work)
        {
            if (work == null) return;
            if (q == null || !q.MainLoop || Thread.CurrentThread == mainThread)
            {
                Tracing.TraceLine("StationConnect: dispatch inline — " + name, TraceLevel.Info);
                work();
                return;
            }
            q.Enqueue((FunctionDel)(() => work()), name);
        }

        /// <summary>Blocks the coordinator between checks; woken by any
        /// observation or by cancellation.</summary>
        private sealed class EventStationWaiter : IStationWaiter, IDisposable
        {
            private readonly ManualResetEventSlim _wake = new ManualResetEventSlim(false);
            private readonly ConnectionAttempt _attempt;
            public EventStationWaiter(ConnectionAttempt attempt)
            {
                _attempt = attempt;
                _attempt.Wake += OnWake;
            }
            private void OnWake() => _wake.Set();
            public void Wait(int maxMs)
            {
                if (maxMs <= 0) return;
                _wake.Wait(maxMs);
                _wake.Reset();
            }
            public void Dispose()
            {
                _attempt.Wake -= OnWake;
                _wake.Dispose();
            }
        }

        // ------------------------------------------------------------------
        // The connect: station first, then read, then decide
        // ------------------------------------------------------------------

        /// <summary>True once the session records were initialised for this attempt.</summary>
        private int _stewardshipSessionAttempt = -1;
        private bool _stewardshipPreAnswered;

        /// <summary>For the production-entry tests: the once-per-attempt
        /// initialisation has run for the current attempt.</summary>
        internal bool StewardshipSessionInitialisedForCurrentAttempt => _stewardshipSessionAttempt == AttemptGen;

        /// <summary>
        /// Initialise the stewardship session ONCE per connection attempt:
        /// clear the records, run the #495 pre-answer migration. Later phases
        /// call the planner without resetting anything. Calling the old
        /// whole-connect routine twice cleared records and could plan a
        /// second global load; this is the smaller correct seam.
        /// </summary>
        internal void InitializeStewardshipSession()
        {
            int gen = AttemptGen;
            if (_stewardshipSessionAttempt == gen) return;
            _stewardshipSessionAttempt = gen;

            lock (_profileRecordLock) _profileSessionRecord.Clear();
            StrandedProfileRestorePoints = Array.Empty<ProfileTypes>();
            _autosaveTurnedOffThisSession = false;
            _liveTxSnapshot = null;
            _liveTxSnapshotChainGeneration = -1;
            _liveTxSnapshotAttempt = -1;
            _pendingLiveTxApplyPreset = null;
            _pendingLiveTxApplyPayload = null;
            _pendingLiveTxApplyOperation = null;

            // Hold before migration (design step 2; Track G review, step 2).
            // The record initialisation above is once per attempt whatever
            // the hold says; the #495 pre-answer is a persisted change and
            // is skipped under it. It is not consumed: the question stays
            // unanswered and the next attempt with the hold lifted migrates.
            if (ChangeNothingActive)
            {
                Tracing.TraceLine("ProfileStewardship: the change-nothing hold is armed — the pre-answer "
                    + "migration is skipped for this attempt; the profile question stays as it was.", TraceLevel.Info);
                _stewardshipPreAnswered = false;
                return;
            }
            _stewardshipPreAnswered = MigrateProfileIntentForKnownRadio();
        }

        /// <summary>
        /// The station-first connect. Replaces the body of GetProfileInfo:
        /// establish the station under the coordinator, then read transmit and
        /// microphone facts FRESH and decide them, then the live transmit-audio
        /// path, then the silent-microphone assessment last. Returns the
        /// honest outcome; nothing here builds a scratch setup (the old
        /// setupFromScratch had no caller and was removed, #59).
        /// </summary>
        internal StationResult EstablishStationOnConnect(bool postImport)
        {
            Tracing.TraceLine("EstablishStationOnConnect:" + postImport, TraceLevel.Info);
            var attempt = StationAttempt;

            // One OPERATION per entry. The connect is operation 1; the
            // post-import re-entry is a later one on the same connection, so
            // anything the earlier operation queued refuses when it runs, and
            // the earlier operation's result travels along as "previous" so a
            // load it sent and never confirmed is still a barrier here. The
            // connection-level records and obligations are untouched.
            var previous = postImport ? LastStationResult : null;
            var operation = attempt.BeginOperation(postImport ? "post-import station re-establishment" : "station establishment on connect");

            // The hold announcement path: GuardSkips traces the skip once, and
            // the coordinator refuses on the same fact. The trace is the
            // operator-facing record that a protection was active.
            GuardSkips("default profile selection on connect (global, tx, mic)");

            if (!postImport) InitializeStewardshipSession();
            else Tracing.TraceLine("EstablishStationOnConnect: post-import entry as " + operation
                + " — records and obligations retained; previous result: " + (previous?.ToString() ?? "none"), TraceLevel.Info);

            StationResult result;
            using (var waiter = new EventStationWaiter(attempt))
            {
                var coordinator = new StationCoordinator(
                    new FlexStationPort(this), RosterTracker, StationTracker, ProfileEvidence,
                    StationPolicies.ForConnect(PresentedStoredIdThisConnect), _stationClock, operation, StationDeadlines.Default(), waiter, previous);
                result = coordinator.Run();
            }
            LastStationResult = result;
            // A leave that arrived DURING the run, with no evidence after it,
            // is checked here at publication as well as on tracker changes
            // (Track G3; re-review section 5).
            ConsiderOwnerProfileLoadOffer();

            if (result.CreationArmed && !string.IsNullOrEmpty(result.PendingCreateName))
            {
                _pendingGlobalCreation = new PendingGlobalCreation(
                    result.PendingCreateName, theRadio?.Serial ?? "", attempt.Generation,
                    "the wanted global was absent from the radio's reported inventory at connect");
                Tracing.TraceLine("StationConnect: armed " + _pendingGlobalCreation
                    + " — created at clean disconnect only if every step-11 condition still holds", TraceLevel.Info);
            }

            if (theRadio != null && operation.IsLive)
            {
                RunPostStationPhase(result, operation);
            }

            // The owner's layout, as it stands once the station is settled,
            // for a later connect that finds company (case 2).
            if (result.StationEstablished) RecordOwnStationLayout("station established");

            Tracing.TraceLine(
                "GetProfileInfo:radio profile autosave="
                + (ProfileEvidence.Snapshot().RadioReportedAutosave?.ToString() ?? "not reported")
                + ", global selection=" + (theRadio?.ProfileGlobalSelection ?? "none")
                + ", " + DescribeUnsavedProfileChanges()
                + ", station outcome=" + result.Outcome, TraceLevel.Info);

            if (theRadio != null) _TotalNumSlices = theRadio.SliceList.Count;

            // Once per connect, and only now (#429): the station has been
            // established, so the radio has answered the connect's info,
            // profile and slice requests and diversity is the radio's word
            // rather than a default. Not on the post-import re-entry, and not
            // on any later census. Trace only.
            if (!postImport) ModelCapabilityCheck.TraceForConnect(theRadio);

            if (postImport && theRadio != null)
            {
                // Two facts, kept apart (review section 8): the IMPORT
                // completed — that is what brought us here, DatabaseImportComplete
                // — and the STATION may or may not have been confirmed after
                // it. Until Track G2 the second chose "import failed".
                var report = ImportReport.For(importCompleted: true, station: result);
                bool ok = report.StationEstablished;
                Tracing.TraceLine("flex import operation complete: import=" + report.ImportCompleted
                    + ", station established=" + ok + " (" + result.Outcome + ")", TraceLevel.Info);
                PCAudio = wasPCAudio;
                if (theRadio.ActiveSlice != null)
                {
                    FilterObj.RXFreqChange(theRadio.ActiveSlice);
                }
                raisePowerEvent(true);
                try { if (System.IO.Directory.Exists(importDir)) System.IO.Directory.Delete(importDir, true); }
                catch (Exception ex) { Tracing.TraceLine("post-import cleanup: " + ex.Message, TraceLevel.Warning); }
                System.Windows.Forms.MessageBox.Show(report.Message, statusHdr, System.Windows.Forms.MessageBoxButtons.OK);
            }
            return result;
        }

        /// <summary>
        /// Steps 8 to 10, run by <see cref="PostStationOrchestrator"/> over
        /// this adapter: owner initialisation under the full gate; transmit
        /// read fresh, planned, sent and CONFIRMED; then microphone read fresh
        /// after that confirmed effect; the live transmit-audio path; the
        /// assessment last. Everything here is wire; the order and the stop
        /// rules are the orchestrator's and are tested against a fake port.
        /// </summary>
        private PostStationResult RunPostStationPhase(StationResult station, StationOperation operation)
        {
            using (var waiter = new EventStationWaiter(operation.Attempt))
            {
                var orchestrator = new PostStationOrchestrator(
                    new FlexPostStationPort(this, operation), _stationClock, waiter, StationDeadlines.Default());
                var result = orchestrator.Run(station, operation);
                LastPostStationResult = result;
                return result;
            }
        }

        /// <summary>The result of the last post-station phase on this
        /// connection, or null. Read by the deferred live-audio continuation
        /// and the connect briefing.</summary>
        public PostStationResult LastPostStationResult { get; private set; }

        /// <summary>The production <see cref="IPostStationPort"/>: FlexBase's
        /// existing helpers behind the orchestrator's narrow interface.</summary>
        private sealed class FlexPostStationPort : IPostStationPort
        {
            private readonly FlexBase _rig;
            private readonly StationOperation _op;
            public FlexPostStationPort(FlexBase rig, StationOperation op) { _rig = rig; _op = op; }

            public StationPolicyFacts ReadPolicyFacts() => _rig.ReadStationPolicyFacts();
            public RosterJudgement RosterForAutomaticWrite() => _rig.RosterJudgementForAutomaticWrite();
            public RosterJudgement RosterForGuestSharedWrite() => _rig.RosterJudgementForGuestSharedWrite();
            public ProfileSituation ReadBaseSituation() => _rig.ReadBaseProfileSituation();
            public ProfileTypeState ReadType(ProfileTypes type, int timeoutMs) =>
                _rig.ReadProfileTypeState(type, _rig.WantedProfilesForThisRadio(), freshAsk: true, timeoutMs: timeoutMs);
            public ProfileActionOutcome SendSelection(ProfileAction action, Func<string> refusalAtSend, Action<CommandReply> onReply) =>
                _rig.DispatchSelectionChecked(action, _op, refusalAtSend, onReply);
            public SelectionObservation LatestReportedSelection(ProfileTypes type) =>
                _rig.ProfileEvidence.Snapshot().ReportedSelectionOf(type);
            public long ProfileSequence => _rig.ProfileEvidence.Sequence;
            public ProfileActionOutcome RunOwnerInitialization(Func<string> refusalAtWrite) => _rig.RunOwnerInitialization(_op, refusalAtWrite);
            public ProfileActionOutcome RunNonOwnerTnfEnable(Func<string> refusalAtWrite) => _rig.RunNonOwnerTnfEnable(_op, refusalAtWrite);
            public ProfileActionOutcome RunLiveAudioAction(ProfileAction action, Func<string> refusalAtSend) =>
                _rig.RunLiveAudioActionChecked(action, _op, refusalAtSend);
            public void AbortLiveAudio(bool autosaveWasTurnedOff) => _rig.AbortLiveAudio(autosaveWasTurnedOff);
            public void RecordSession(IEnumerable<ProfileSessionRecord> records)
            {
                lock (_rig._profileRecordLock) _rig._profileSessionRecord.AddRange(records);
            }
            public void Conclude(PostStationResult result) => _rig.ConcludePostStationPhase(result);
            public void Trace(string line, bool warn) =>
                Tracing.TraceLine("StationConnect: " + line, warn ? TraceLevel.Warning : TraceLevel.Info);
        }

        /// <summary>
        /// The owner's generic connect-time writes — TNF, MicInput, TX1, and
        /// the CW keyer restore — run INSIDE the
        /// established-station phase under the full gate (hold, intent,
        /// ownership, roster, station established), before the final profile
        /// choices, DISPATCHED with the orchestrator's recheck immediately
        /// before the writes (Track G3). Until Track G2 they ran from
        /// mainThreadProc after the whole phase and its assessment, on any
        /// outcome (review step 8); until Track G3 the keyer restore was
        /// merely permitted here and applied by issue7620 after the profile
        /// decisions and the assessment, and TNF was written at Connect
        /// before any fact existed. The keyer values are written to the
        /// radio directly — the i_* setters enqueue through a loop that is
        /// not up yet and would drop them. Until #1375 (2026-12-11) this also
        /// wrote VOX off and CW break-in off; it no longer touches either.
        /// </summary>
        private ProfileActionOutcome RunOwnerInitialization(StationOperation operation, Func<string> refusalAtWrite)
        {
            var radio = theRadio;
            if (radio == null) return ProfileActionOutcome.Failed;
            bool written = false;
            string refusal = null;
            DispatchStationWork("owner initialisation", () =>
            {
                refusal = refusalAtWrite?.Invoke();
                if (refusal != null) return;
                if (operation.IsEnded) { refusal = "operation ended: " + operation.WhyNotLive; return; }
                var r = theRadio;
                if (r == null) { refusal = "no radio"; return; }
                // radio set tnf_enabled=1 — station-global and radio-
                // persistent, a Jim-era line the write-path audit named (1.4).
                //
                // THIS IS GATED ON THE PROFILE INTENT ON PURPOSE, and a review
                // once asked for the gate to be removed. Noel ruled it stays,
                // 2026-09-23: "If the owner says to leave stuff alone we need
                // to leave junk alone." So an owner whose intent is LeaveAlone
                // or NotAnswered gets TNF from no branch at all, and that is
                // the behaviour, not an oversight. The register's #590 said
                // the opposite for one day and was corrected; do not "fix"
                // this from a summary. Loosening the entry test would also
                // loosen it for MicInput, TX1 and the keyer below.
                r.TNFEnabled = true;
                if (!RemoteRig)
                {
                    // mic_input is station-global and outlives the session (audit 1.7).
                    SetMicInputTracked(r, "mic");   // echoed to its writer; its echo tied to this write (round six)
                }
                // VOX and CW break-in are NOT written here, on purpose (#1375,
                // RULED by Noel 2026-12-11 13:56, shape A1: "that way it keeps
                // what it's set in the mic profile"). Jim's "Turn the Vox off"
                // wrote both off on every open (2.2.5.7, 2019, no reason
                // recorded). VOX lives in the radio's MICROPHONE profile, which
                // autosaves (#678), so that write very likely erased the
                // owner's stored VOX rather than overriding it for a session,
                // and it hit exactly the owner who asked us to manage their
                // profiles. Break-in is the CW half of the same feature and
                // goes with it. Do not put either back without a new ruling:
                // writing VOX ON here instead would be a VOX enable edge on
                // every connect (#819).
                // TX1 RCA by default for compatibility: an interlock write,
                // radio-persistent, on every open.
                r.TX1Enabled = true;
                ApplyKeyerRestoreToRadio(r);
                written = true;
            });
            if (!written && refusal == null)
            {
                await(() => written || refusal != null || operation.IsEnded, StationDeadlines.Default().TxMicEffectMs);
            }
            if (refusal != null)
            {
                Tracing.TraceLine("StationConnect: owner initialisation NOT written — " + refusal, TraceLevel.Warning);
                return ProfileActionOutcome.Refused;
            }
            if (!written) return ProfileActionOutcome.Queued;
            Tracing.TraceLine("StationConnect: owner initialisation written (TNF on, MicInput, TX1 on, keyer restore; VOX and CW break-in left as the radio has them)",
                TraceLevel.Info);
            return ProfileActionOutcome.Confirmed;
        }

        /// <summary>
        /// A NON-OWNER, alone on the radio, turning TNF on when the radio
        /// says it is off. REFINED by Noel 2026-09-22 21:37, in his words:
        /// <i>"A non-owner could set it if they're the only person on, but if
        /// the TNF is enabled, i.e. turned on by the owner, don't allow a
        /// change. If it's disabled, then the non-owner should be able to
        /// turn it on and set it temporarily. Connect will help with all this
        /// junk."</i>
        /// <para>
        /// The decision is <see cref="NonOwnerTnfGate"/>'s and is taken
        /// INSIDE the dispatched delegate, where the facts, the guest's
        /// roster authority and the radio's own TNF state are all read at the
        /// moment of the write. Nothing else of the owner initialisation is a
        /// non-owner's to make.
        /// </para>
        /// <para>
        /// "Temporarily" is not built: the put-back on disconnect needs the
        /// legacy put-back executor, which is a further track, so TNF stays
        /// on after the non-owner leaves. That limit is the ruling's own.
        /// </para>
        /// </summary>
        private ProfileActionOutcome RunNonOwnerTnfEnable(StationOperation operation, Func<string> refusalAtWrite)
        {
            var radio = theRadio;
            if (radio == null) return ProfileActionOutcome.Failed;
            bool written = false;
            string refusal = null;
            DispatchStationWork("non-owner TNF", () =>
            {
                refusal = refusalAtWrite?.Invoke();
                if (refusal != null) return;
                if (operation.IsEnded) { refusal = "operation ended: " + operation.WhyNotLive; return; }
                var r = theRadio;
                if (r == null) { refusal = "no radio"; return; }
                refusal = NonOwnerTnfGate.Refusal(ReadStationPolicyFacts(), RosterJudgementForGuestSharedWrite(), r.TNFEnabled);
                if (refusal != null) return;
                r.TNFEnabled = true;
                written = true;
            });
            if (!written && refusal == null)
            {
                await(() => written || refusal != null || operation.IsEnded, StationDeadlines.Default().TxMicEffectMs);
            }
            if (refusal != null)
            {
                Tracing.TraceLine("StationConnect: TNF NOT set by this non-owner connection — " + refusal, TraceLevel.Info);
                return ProfileActionOutcome.Refused;
            }
            if (!written) return ProfileActionOutcome.Queued;
            Tracing.TraceLine("StationConnect: TNF turned on by this non-owner connection, alone on the radio and with it off; "
                + "it is NOT put back on disconnect (the put-back executor is a further track)", TraceLevel.Info);
            return ProfileActionOutcome.Confirmed;
        }

        /// <summary>The operator's saved CW keyer setup (issue7620.xml), read
        /// fresh and written to the radio's properties directly: the same
        /// values the i_* setters would enqueue, made here because the loop
        /// is not up and this is the owner's gated moment.</summary>
        private void ApplyKeyerRestoreToRadio(Radio r)
        {
            // No saved setup, no writes — as issue7620 always behaved. An
            // unreadable operator directory is traced, never thrown into the
            // owner initialisation.
            string fileName;
            try { fileName = OperatorsDirectory + '\\' + "issue7620.xml"; }
            catch (Exception ex)
            {
                Tracing.TraceLine("StationConnect: keyer restore skipped — the operator directory is not available: " + ex.Message, TraceLevel.Warning);
                return;
            }
            if (!System.IO.File.Exists(fileName))
            {
                Tracing.TraceLine("StationConnect: keyer restore skipped — no saved keyer setup (" + fileName + ")", TraceLevel.Info);
                return;
            }
            issue7620(false);                      // reads the file into cfgData; writes nothing
            var cfg = cfgData;
            if (cfg == null) return;
            // Only what the operator's file actually holds (#879 repair three):
            // a field with no value of theirs is left as the radio has it,
            // never set to a default they did not choose.
            if (cfg.BreakinDelaySpecified) r.CWDelay = cfg.BreakinDelay;
            if (cfg.SidetoneGainSpecified) r.TXCWMonitorGain = cfg.SidetoneGain;
            if (cfg.SidetonePitchSpecified) r.CWPitch = cfg.SidetonePitch;
            if (cfg.CWReverseSpecified) r.CWSwapPaddles = cfg.CWReverse;
            if (cfg.CWLEnabledSpecified) r.CWL_Enabled = cfg.CWLEnabled;
            if (cfg.KeyerSpecified)
            {
                r.CWIambic = cfg.Keyer != IambicValues.off;
                if (cfg.Keyer != IambicValues.off)
                {
                    r.CWIambicModeA = cfg.Keyer == IambicValues.iambicA;
                    r.CWIambicModeB = cfg.Keyer == IambicValues.iambicB;
                }
            }
            if (cfg.KeyerSpeedSpecified) r.CWSpeed = cfg.KeyerSpeed;
        }

        /// <summary>Everything is said, then the assessment, last. Repair only
        /// when the orchestrator says so, and only after any deferred
        /// live-audio work has completed or ended uncertain.</summary>
        private void ConcludePostStationPhase(PostStationResult result)
        {
            NoteStationOutcome(LastStationResult);
            if (result.Situation != null)
            {
                StrandedProfileRestorePoints = ProfileStewardship.StrandedRestorePoints(result.Situation).ToArray();
                AnnounceConnectStewardship(result.Situation, result.Plan, _stewardshipPreAnswered, result.LiveAudioApplied);
            }
            if (result.LiveAudioDeferred)
            {
                // The deferred apply runs on the command loop after this
                // phase returns; the assessment follows IT, not this call.
                _pendingAssessmentMayRepair = result.MayRepairMicrophone;
                _pendingAssessmentOwed = true;
                Tracing.TraceLine("StationConnect: the silent-microphone assessment is deferred until the live "
                    + "transmit-audio apply has completed or ended uncertain", TraceLevel.Info);
                return;
            }
            CheckMicProfileForSilentTx(mayRepair: result.MayRepairMicrophone);
        }

        private bool _pendingAssessmentOwed;
        private bool _pendingAssessmentMayRepair;

        /// <summary>Tell the operator, once, when the station could not be
        /// confirmed or failed — retained resources, no default fill, retry
        /// through the connection UI. Healthy outcomes stay quiet.</summary>
        private void NoteStationOutcome(StationResult station)
        {
            if (SuppressSpeech || station == null) return;
            string full = null;
            string brief = null;
            var slices = ("slices", station.OwnSlicesAtEnd.ToString());
            switch (station.Outcome)
            {
                case StationOutcome.Unconfirmed:
                    // Reachable now only when the evidence genuinely did not
                    // arrive inside the station phase (no list re-report, or no
                    // slice, or permission changed after the send), since #639
                    // retired the placeholder that made EVERY owner connect end
                    // here. A restore the radio completed as measured is
                    // RestoredConfirmed and says nothing.
                    // The brief form, APPROVED by Noel at the 2026-10-21 fold
                    // (Fold 3). Noel,
                    // 2026-10-19: "'nothing was restored on top' makes no sense
                    // to me." It now says what happened and what it cost: the
                    // restore was not confirmed, so the transmit and microphone
                    // setup that runs only on a confirmed station was skipped.
                    full = Lexicon.Get("settings.profile_station.unconfirmed", slices);
                    brief = Lexicon.Get("settings.profile_station.unconfirmed_brief");
                    break;
                case StationOutcome.Failed:
                    full = Lexicon.Get("settings.profile_station.failed", slices);
                    brief = Lexicon.Get("settings.profile_station.failed_brief");
                    break;
                case StationOutcome.PolicySkipped:
                    // An OWNER who expected a restore and did not get one is
                    // told why, in the roster's own terms — and uncertainty is
                    // named as uncertainty, never as a person. A radio the
                    // policy never considered (unanswered, guest, held) has
                    // its own sentences elsewhere and stays quiet here.
                    if (station.RosterAtDecision != null)
                    {
                        string why;
                        switch (station.RosterAtDecision.Verdict)
                        {
                            case RosterVerdict.OthersPresent:
                                why = Lexicon.Get("settings.profile_guest.why.another_operator"); break;
                            case RosterVerdict.Unknown:
                                why = Lexicon.Get("settings.profile_guest.why.roster_unknown"); break;
                            default:
                                why = Lexicon.Get("settings.profile_station.why.not_chosen"); break;
                        }
                        full = Lexicon.Get("settings.profile_station.not_restored", ("why", why), slices);
                        brief = Lexicon.Get("settings.profile_station.not_restored_brief");
                    }
                    break;
            }

            if (full != null)
            {
                ConnectBriefing.Current.Note(new ConnectFact(
                    ConnectFactKind.ProfileStewardship, full, brief,
                    VerbosityLevel.Terse, Speech.SpeechSubject.ProfileStationOutcome, alarm: false));
            }

            // Case 2 of the 2026-09-22 ruling: the owner found company. Say
            // the profile was not loaded over them, what was put on the free
            // slices instead, and what the operator may do themselves.
            // FOR NOEL'S PROSE REVIEW: settings.profile_station.company.*
            if (station.OwnerRefusedForCompany)
            {
                var p = station.Placement;
                string sentence;
                if (p.Placed > 0)
                {
                    sentence = Lexicon.Get("settings.profile_station.company.frequencies_placed",
                        ("placed", p.Placed.ToString()), ("wanted", p.Wanted.ToString()));
                }
                else if (p.Stop == PlacementStop.NoLayoutKnown)
                {
                    // RULED 2026-09-22 21:26. Noel: "The radio by default for
                    // some reason gives you 14.100 default ... I suppose you
                    // could tell the ham and then just give 'em 14.100,
                    // better to give them something rather than nothing."
                    // Say how many slices there are and that the RADIO chose
                    // the frequency; the app never names one.
                    //
                    // The wording is chosen from the number of slices
                    // OBTAINED and reads no capacity at all, so it must not
                    // explain the count. The one-slice sentence used to say
                    // "only one slice was free" — untrue whenever a second
                    // request timed out with slots still free. RULED
                    // 2026-09-23 04:44: asked whether to say what happened
                    // rather than why, Noel said "yes that's good." All three
                    // sentences now report the outcome; the clause that IS
                    // established — no layout on this computer — stays.
                    int added = station.Allocation.Obtained;
                    sentence = added == 0
                        ? Lexicon.Get("settings.profile_station.company.no_layout_known_none")
                        : added == 1
                            ? Lexicon.Get("settings.profile_station.company.no_layout_known_one")
                            : Lexicon.Get("settings.profile_station.company.no_layout_known_many",
                                ("slices", added.ToString()));
                }
                else
                {
                    sentence = Lexicon.Get("settings.profile_station.company.nothing_placed");
                }
                ConnectBriefing.Current.Note(new ConnectFact(
                    ConnectFactKind.ProfileStewardship, sentence,
                    Lexicon.Get("settings.profile_station.company.brief"),
                    VerbosityLevel.Terse, Speech.SpeechSubject.ProfileStationCompany, alarm: false));
            }

            // No station at all, and the reason is the open bench question:
            // say so, once, or an operator with silence on every slice key
            // concludes the application is broken.
            if (!station.StationEstablished && station.OwnSlicesAtEnd == 0
                && station.Allocation.Stop == AllocationStop.MaterializationUnknown)
            {
                ConnectBriefing.Current.Note(new ConnectFact(
                    ConnectFactKind.ProfileStewardship,
                    Lexicon.Get("settings.profile_station.no_slices"),
                    Lexicon.Get("settings.profile_station.no_slices_brief"),
                    VerbosityLevel.Critical, Speech.SpeechSubject.ProfileStationSlices, alarm: false));
            }
        }


        // ------------------------------------------------------------------
        // Executing one action with the recheck inside the dispatched work
        // ------------------------------------------------------------------

        /// <summary>
        /// One live-audio step (autosave off, capture, apply), each DISPATCHED
        /// with the orchestrator's recheck inside the delegate immediately
        /// before its write (Track G3; until then autosave and capture ran
        /// without any dispatched validation, and the post-import apply ran
        /// the setters ungated and called enqueueing Confirmed).
        /// </summary>
        private ProfileActionOutcome RunLiveAudioActionChecked(ProfileAction action, StationOperation operation, Func<string> refusalAtSend)
        {
            var radio = theRadio;
            if (radio == null || action == null) return ProfileActionOutcome.Failed;

            Tracing.TraceLine(
                "ProfileStewardship: " + action.Kind + " " + ProfileStewardship.Label(action.ProfileType)
                + " '" + action.ProfileName + "' — " + action.Because, TraceLevel.Info);

            switch (action.Kind)
            {
                case ProfileActionKind.TurnAutosaveOff:
                    return RunGatedLiveAudioStep("autosave off for the visit", operation, refusalAtSend, () =>
                    {
                        bool confirmed = SetRadioProfileAutosaveGuest(false);
                        // The live cleanup flag and the durable disk notice
                        // are two obligations. Track G2 moved the flag's only
                        // true assignment into a pure orchestrator local and
                        // never copied it back, so a confirmed OFF was not
                        // restored at clean teardown (re-review, step 9).
                        if (confirmed) _autosaveTurnedOffThisSession = true;
                        return confirmed;
                    });

                case ProfileActionKind.CaptureLiveTransmitAudio:
                    return RunGatedLiveAudioStep("capture of the live transmit audio", operation, refusalAtSend, CaptureLiveTransmitAudio);

                case ProfileActionKind.ApplyLocalTransmitAudio:
                    {
                        // The payload is captured NOW and applied as captured:
                        // a fresh lookup by name at apply time could find a
                        // preset the operator edited meanwhile.
                        var payload = FindLocalTransmitAudioProfile(action.ProfileName);
                        if (payload == null)
                        {
                            Tracing.TraceLine("ProfileStewardship: the local profile '" + action.ProfileName
                                + "' is gone at deferral; nothing will be applied.", TraceLevel.Error);
                            return ProfileActionOutcome.Failed;
                        }
                        string refusal = refusalAtSend?.Invoke();
                        if (refusal != null)
                        {
                            Tracing.TraceLine("ProfileStewardship: the live transmit-audio apply was NOT queued — " + refusal, TraceLevel.Warning);
                            return ProfileActionOutcome.Refused;
                        }
                        _pendingLiveTxApplyPreset = action.ProfileName;
                        _pendingLiveTxApplyPayload = payload;
                        _pendingLiveTxApplyAttempt = operation.Attempt.Generation;
                        // The operation that QUEUED it, checked at its run:
                        // the current operation being live says nothing
                        // about this one (Track G2 re-review, step 1).
                        _pendingLiveTxApplyOperation = operation;
                        if (q != null && q.MainLoop)
                        {
                            // The loop is running (the post-import entry).
                            // ONE path: the same gated apply the connect
                            // defers to, queued behind whatever is pending,
                            // with its own continuation to record the
                            // put-back. Never the ungated ApplyTo that called
                            // enqueue success "confirmed" (re-review, step 9).
                            q.Enqueue((FunctionDel)ApplyDeferredGuestTransmitAudio, "deferred guest transmit audio (post-import)");
                            Tracing.TraceLine("ProfileStewardship: the live transmit-audio apply is queued to the running command loop; "
                                + "the gate, the held payload and the captured chain generation are revalidated there and inside every setter.", TraceLevel.Info);
                            return ProfileActionOutcome.Deferred;
                        }
                        Tracing.TraceLine(
                            "ProfileStewardship: deferring the live transmit-audio apply until the command loop is running; "
                            + "permission, the held payload and the captured chain generation are revalidated there and inside every setter.", TraceLevel.Info);
                        return ProfileActionOutcome.Deferred;
                    }

                default:
                    return RunProfileAction(action) ? ProfileActionOutcome.Sent : ProfileActionOutcome.Failed;
            }
        }

        /// <summary>Dispatch one live-audio safety step with the recheck
        /// inside the delegate, immediately before the step's write, and
        /// report only what the step itself confirmed.</summary>
        private ProfileActionOutcome RunGatedLiveAudioStep(string what, StationOperation operation, Func<string> refusalAtSend, Func<bool> step)
        {
            bool ran = false;
            bool confirmed = false;
            string refusal = null;
            DispatchStationWork("live audio: " + what, () =>
            {
                refusal = refusalAtSend?.Invoke();
                if (refusal != null) return;
                if (operation.IsEnded) { refusal = "operation ended: " + operation.WhyNotLive; return; }
                confirmed = step();
                ran = true;
            });
            if (!ran && refusal == null)
            {
                await(() => ran || refusal != null || operation.IsEnded, StationDeadlines.Default().AutosaveAndCaptureMs);
            }
            if (refusal != null)
            {
                Tracing.TraceLine("ProfileStewardship: " + what + " NOT run — " + refusal, TraceLevel.Warning);
                return ProfileActionOutcome.Refused;
            }
            if (!ran) return ProfileActionOutcome.Queued;
            return confirmed ? ProfileActionOutcome.Confirmed : ProfileActionOutcome.Failed;
        }

        /// <summary>
        /// The live-audio sequence aborted on its safety step. THIS sequence
        /// applied nothing and owes nothing; what an EARLIER operation on the
        /// same connection recorded is an obligation and is kept, and while
        /// such a record exists autosave stays off (see
        /// <see cref="LiveAudioAbortPlan"/>). Until Track G3 the abort
        /// removed every live record and restored autosave regardless.
        /// </summary>
        private void AbortLiveAudio(bool autosaveWasTurnedOff)
        {
            bool priorRecord;
            lock (_profileRecordLock) priorRecord = _profileSessionRecord.Any(r => r.LiveTransmitAudio);
            var plan = LiveAudioAbortPlan.Decide(autosaveWasTurnedOff, _autosaveTurnedOffThisSession, priorRecord);
            Tracing.TraceLine("ProfileStewardship: live-audio abort — " + plan.Reason, TraceLevel.Warning);
            if (plan.RestoreAutosave) RestoreRadioAutosaveAfterAbort();
            _pendingLiveTxApplyPreset = null;
            _pendingLiveTxApplyPayload = null;
            _pendingLiveTxApplyOperation = null;
        }

        /// <summary>
        /// Dispatch a transmit or microphone selection with every permission
        /// re-read INSIDE the dispatched delegate: the orchestrator's refusal
        /// (operation, phase, facts, stewardship, strict roster) first, then
        /// the radio-side checks (list membership, MayCreate).
        /// </summary>
        private ProfileActionOutcome DispatchSelectionChecked(ProfileAction action, StationOperation operation, Func<string> refusalAtSend, Action<CommandReply> onReply)
        {
            var radio = theRadio;
            if (radio == null || action == null) return ProfileActionOutcome.Failed;
            bool sent = false;
            string refusal = null;
            DispatchStationWork("stewardship " + ProfileStewardship.Label(action.ProfileType) + " selection", () =>
            {
                refusal = refusalAtSend?.Invoke();
                if (refusal != null) return;
                // The load goes through the reply-bearing path, NOT the
                // FlexLib setter: the setter pre-assigns its cache and the
                // vendor then skips the "profile tx current=" status that
                // repeats it, so a load that took reported nothing (Track G2
                // re-review, step 8). The reply is the acknowledgment; the
                // status, when the selection changed, is a genuine report.
                // An earlier build's restore point of this type appearing
                // since planning means what is loaded right now is that
                // session's profile, not the owner's; the planner refuses on
                // it and so does the write (Track G3, the send-time set).
                string restorePoint = ProfileRestorePoints.NameFor(action.ProfileType);
                switch (action.ProfileType)
                {
                    case ProfileTypes.tx:
                        if (radio.ProfileTXList.Contains(restorePoint)) { refusal = "a transmit restore point is on the radio; leaving it for the offered restore"; return; }
                        if (!radio.ProfileTXList.Contains(action.ProfileName))
                        {
                            if (!action.MayCreate) { refusal = "transmit profile absent and creation not permitted"; return; }
                            using (OwnProfileWrite()) radio.CreateTXProfile(action.ProfileName);
                        }
                        break;
                    case ProfileTypes.mic:
                        if (radio.ProfileMICList.Contains(restorePoint)) { refusal = "a microphone restore point is on the radio; leaving it for the offered restore"; return; }
                        if (!radio.ProfileMICList.Contains(action.ProfileName))
                        {
                            if (!action.MayCreate) { refusal = "microphone profile absent and creation not permitted"; return; }
                            using (OwnProfileWrite()) radio.CreateMICProfile(action.ProfileName);
                        }
                        break;
                    default:
                        refusal = "the global type is decided by the station coordinator, never here";
                        return;
                }
                refusal = SendRadioCommandWithReply(radio, ProfileLoadCommand(action.ProfileType, action.ProfileName), onReply);
                if (refusal != null) return;
                sent = true;
            });

            if (!sent && refusal == null)
            {
                // Queued to the command loop from another thread: report only
                // after the delegate really ran, within a bound.
                await(() => sent || refusal != null || operation.IsEnded, StationDeadlines.Default().TxMicEffectMs);
            }
            if (refusal != null)
            {
                Tracing.TraceLine("ProfileStewardship: " + action + " NOT sent — " + refusal, TraceLevel.Warning);
                return ProfileActionOutcome.Refused;
            }
            return sent ? ProfileActionOutcome.Sent : ProfileActionOutcome.Queued;
        }

        // ------------------------------------------------------------------
        // Generic connect-time radio-persistent writes (design step 8)
        // ------------------------------------------------------------------

        /// <summary>
        /// The startup chain's radio-persistent writes — MicInput, TX1, the
        /// CW keyer restore (and VOX and CW break-in off until #1375 removed
        /// those two writes) — are the OWNER's to make.
        /// On any other connection they would overwrite the owner's chain
        /// outside anything the live-audio snapshot captures, so they are
        /// suppressed rather than merely moved (design step 8; ruling #590).
        /// True when the write is skipped, and it traces why.
        /// </summary>
        private bool OwnerOnlyWriteSkips(string what)
        {
            if (GuardSkips(what)) return true;
            var serial = theRadio?.Serial;
            var ownership = string.IsNullOrEmpty(serial) ? RadioOwnership.Unset : RadioConfig.OwnershipOf(serial);
            if (ownership == RadioOwnership.Mine) return false;
            Tracing.TraceLine("StationConnect: skipped '" + what + "' — this radio is not declared ours ("
                + ownership + "); a guest writes nothing shared", TraceLevel.Info);
            return true;
        }

        // ------------------------------------------------------------------
        // The deferred disconnect-time create (#578, design step 11)
        // ------------------------------------------------------------------

        /// <summary>
        /// Create the previously missing global, at clean disconnect, only if
        /// every step-11 condition still holds — revalidated here, not
        /// remembered from connect — and confirm the save by radio-reported
        /// inventory readback within a bound, else report "unconfirmed, not
        /// saved". Never overwrites an intervening profile of the name; never
        /// loads what it created.
        /// </summary>
        private bool CreatePendingGlobalAtDisconnect()
        {
            var pending = _pendingGlobalCreation;
            if (pending == null) return false;
            var radio = theRadio;
            if (radio == null)
            {
                Tracing.TraceLine("saveNewGlobalProfile: NOT creating " + pending + " — no radio", TraceLevel.Warning);
                _pendingGlobalCreation = null;
                return false;
            }

            // Under the teardown operation (begun by Disconnect, so every
            // earlier operation's queued work refuses), the decision is
            // made INSIDE the dispatched delegate against a fresh inventory
            // request; see DeferredCreationRun. A save that went out without
            // readback is retained as uncertain and never sent again.
            var attempt = StationAttempt;
            var operation = attempt.CurrentOperation is StationOperation live && live.IsLive && live.Why.StartsWith("teardown", StringComparison.Ordinal)
                ? live
                : attempt.BeginOperation("teardown: disconnect-time create");
            CreationResult result;
            using (var waiter = new EventStationWaiter(attempt))
            {
                result = new DeferredCreationRun(
                    new FlexStationPort(this), ProfileEvidence, RosterTracker, StationPolicies.Current,
                    _stationClock, waiter, StationDeadlines.Default()).Run(pending, operation, LastStationResult);
            }
            LastCreationResult = result;
            if (result.Outcome == CreationOutcome.Unconfirmed)
            {
                _uncertainGlobalCreation = pending;
            }
            _pendingGlobalCreation = null;
            return result.Outcome == CreationOutcome.Confirmed;
        }

        /// <summary>The last disconnect-time create's outcome, or null.</summary>
        public CreationResult LastCreationResult { get; private set; }

        /// <summary>A create whose save went out and was never confirmed. Not
        /// claimed saved, not sent again; a later explicit save of the same
        /// name is the operator's own act.</summary>
        private PendingGlobalCreation _uncertainGlobalCreation;
    }
}
