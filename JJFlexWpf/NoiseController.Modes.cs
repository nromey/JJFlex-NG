using System;
using System.Collections.Generic;
using System.Linq;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    public sealed partial class NoiseController
    {
        // ────────────────────────────────────────────────────────────────
        //  Per-mode memory (E6): replaces the retired "Voice Modes Only" gate
        // ────────────────────────────────────────────────────────────────

        public NoiseModeMemoryConfig? Memory => _config()?.NoiseModeMemory;

        /// <summary>The mode group the controller believes the radio is in.</summary>
        public NoiseModeGroup CurrentGroup => _group ?? NoiseModeRules.GroupOf(_radio()?.Mode);

        /// <summary>
        /// Connect: the saved settings are in the slots; now the current mode's
        /// group is entered as any mode change enters one, so a group with
        /// nothing remembered gets its starting point if a slot is on (ruled
        /// 2026-11-07 21:18, question 6). Listen to what was removed is
        /// cleared on every connect.
        /// </summary>
        public void Attach(string mode)
        {
            _group = null;
            ReleaseBounceHold();
            WriteRadioIntents("connect");
            _zeroRestore = null;
            ClearListening();
            EnterGroup(mode, attaching: true);
        }

        /// <summary>
        /// Write every held intent for the levels the radio never reports
        /// back (ruled 2026-11-07, question 16), on connect and when the
        /// active slice changes: those levels are per slice, and the app cannot
        /// otherwise make a level it cannot read true on the new slice. An
        /// intent never set writes nothing. Each write is traced.
        /// Only levels with <c>ReportedBack: false</c> are written, which since
        /// the Track E follow-up is NR Filter's alone: Legacy NR, Spectral NR
        /// and Legacy Auto-Notch are read from the radio (#1012), and on
        /// connect they follow whatever the radio already has, so an intent
        /// saved for them before is never written (ruled by Noel 2026-11-11
        /// 20:30, S12, "go with radio").
        /// </summary>
        public void WriteRadioIntents(string why)
        {
            var r = _radio();
            if (r == null || r.Serial.Length == 0) return;
            foreach (var e in _catalog.Entries.Where(e => e.Side == DenoiseSide.Radio && e.Level is { ReportedBack: false }))
            {
                if (_intents.Get(r.Serial, e.Id) is not int level) continue;
                if (RadioRefusal(e, r, out _) != null) continue;
                level = Math.Clamp(level, e.Level!.Min, e.Level.Max);
                r.WriteLevel(e, level);
                System.Diagnostics.Trace.WriteLine($"NoiseController: wrote {e.Id} level {level} from the held intent ({why})");
            }
        }

        private int? _activeSlice;

        /// <summary>
        /// The active slice, reported by the surfaces' poll and by the layer's
        /// slice jump (LayerSliceJump, the moment it is asked for). A change of
        /// number writes the held intents to the new slice. Every report also
        /// asks whether the slice the radio READS has changed
        /// (<see cref="FollowActiveSlice"/>): a jump's number changes at once,
        /// but the radio reads the new slice only after the queued activation
        /// has run, and it is that moment, at the poll or at the next write,
        /// that the Escape picture is read again (repair round 2, B1).
        /// </summary>
        public void NoteActiveSlice(int slice)
        {
            if (_activeSlice != slice)
            {
                bool first = _activeSlice == null;
                _activeSlice = slice;
                if (!first) WriteRadioIntents("the active slice changed");
            }
            FollowActiveSlice();
            FollowReceiveMode("the active slice was reported");
        }

        /// <summary>
        /// #1123 (ruled S12, 2026-11-18 08:30: yes): computer noise reduction
        /// follows the ACTIVE slice's mode when the operator moves to a slice in
        /// another mode, exactly as per-mode memory follows a mode change. The
        /// radio reports a mode change only for the active slice
        /// (<c>FlexBase</c>'s DemodMode case raises <c>ModeChanged</c> only
        /// while that slice is active), and a change of WHICH slice is active
        /// raises nothing; the slice's own mode simply becomes the active mode
        /// (<c>FlexBase</c>'s ActiveSlice case writes it). So whenever the
        /// active slice is reported (Home's poll, the layer's slice jump, and the
        /// main window's poll whether or not Home is shown), the receive mode's
        /// group is compared with the group the controller is in, and a
        /// difference is entered through the one mode-group path
        /// (<see cref="OnModeChanged"/>'s), its sentence queued behind whatever
        /// is being said. The noise picture stays global per mode group, never
        /// per slice. Nothing happens before a connect has entered a group, and
        /// a mode change the radio also reports is entered once: whichever road
        /// arrives second finds the group already entered.
        /// </summary>
        /// <param name="why">Trace prose.</param>
        public void FollowReceiveMode(string why)
        {
            if (_group is not { } now || _radio() is not { } r) return;
            string mode = r.ReceiveMode;
            if (mode.Length == 0) return;
            if (NoiseModeRules.GroupOf(mode) == now)
            {
                // The group already entered: nothing to enter, but a report held
                // against it is superseded by this newer observation, exactly as
                // on the event road (repair 1, F2).
                if (_bounceHold != null) ArriveAtMode(mode, why);
                return;
            }
            System.Diagnostics.Trace.WriteLine($"NoiseController: the active slice's mode {mode} is another mode group; entering it ({why})");
            ArriveAtMode(mode, why);   // through the bounce rule too (#1124): the poll reads the same stale status
        }

        public void Detach()
        {
            RetireHelperNotice("the radio disconnected");
            ClearModeAnswerHolds();
            ReleaseBounceHold();
            _enteredSinceRequest = false;
            _activeSlice = null;
            _live = null;
            _readingSlice = null;
            _group = null;
            _zeroRestore = null;
            foreach (var pending in _settling.Values) pending.Dispose();
            _settling.Clear();
            _pendingChoice.Clear();
            _switchShadow.Clear();
            ClearLevelAnswers();
            Current = null;
        }

        /// <summary>
        /// A mode change. Entering a group the operator has used puts back
        /// what it remembers, and says so only if something changed. Entering
        /// a group with nothing remembered while a computer slot is on applies
        /// that group's starting point, and says so. NNR's model and NR2's
        /// noise tracking follow CW.
        /// </summary>
        public void OnModeChanged(string mode) => ArriveAtMode(mode, "the radio reported a mode");

        // ── A stale mode status after the app's own request (#1124) ──

        /// <summary>
        /// The bound on the stale-status hold (#1124), counted from the app's
        /// REQUEST: a report that moves the group again is held only if it
        /// arrives less than this long after the request, and the hold ends this
        /// long after the request whenever the report arrived, so a mode the
        /// radio really keeps is followed at most this long after the operator
        /// asked. Measured on disk, the 8600 under the e4 harness's polling
        /// (trace JJFlexRadioTrace-20261112-020102, four bounces): the answer
        /// came 506 to 523 ms after the menu request, the stale report 606 to
        /// 632 ms, and the return to the requested mode 781 to 866 ms. The bound
        /// covers the latest return with about 630 ms to spare. The margin is a
        /// judgement: four bounces on one radio under one kind of load.
        /// </summary>
        internal const int ModeBounceWindowMs = 1500;

        private long _modeRequestedAt = long.MinValue / 2;
        private bool _enteredSinceRequest;
        private IDisposable? _bounceHold;
        private string? _heldMode;
        // Which hold is current (repair 1, F3): the app's scheduler posts its
        // action after its timer has gone, so cancelling a hold cannot retract
        // an action already posted. Each hold takes a new number and every
        // release moves it on; a posted action whose number is no longer current
        // does nothing. Never reset, so it holds across a detach and attach.
        private int _bounceGeneration;

        /// <summary>
        /// The app has just asked the radio for a mode (#1124): every road does,
        /// through <c>MainWindow.NoteModeChoice</c>, which a mode request and a
        /// band jump both pass. The first group change reported after it is the
        /// answer and is entered at once, as always. Another group change
        /// reported within <see cref="ModeBounceWindowMs"/> contradicts the
        /// answer the radio has just given, and is HELD: a status the radio
        /// repeats from before the request when another client connects (seen
        /// on the 8600 under the harness's polling: CW, USB, CW within 325 ms,
        /// and a false "Back in a voice mode" spoken between two CW sentences).
        /// If the group comes back while held, the bounce is dropped and nothing
        /// is said; if the window passes with the other group still reported,
        /// that group is entered then, so a mode the radio really keeps (it
        /// refused the request, say) is followed, only later.
        /// </summary>
        public void NoteModeRequested()
        {
            // A newer request supersedes a report held against an older one
            // (repair 1, F1): this request's own answer is taken at once.
            if (_bounceHold != null)
            {
                System.Diagnostics.Trace.WriteLine($"NoiseController: dropped a held mode report ({_heldMode}); a newer mode request supersedes it");
                ReleaseBounceHold();
            }
            _modeRequestedAt = _clock();
            _enteredSinceRequest = false;
        }

        /// <summary>A reported mode, on either road (the radio's mode report, or the active slice's mode at a poll), through the bounce rule.</summary>
        private void ArriveAtMode(string mode, string why)
        {
            var g = NoiseModeRules.GroupOf(mode);
            if (_bounceHold != null)
            {
                _heldMode = mode;
                if (_group != g) return;   // still another group: the hold decides
                ReleaseBounceHold();
                System.Diagnostics.Trace.WriteLine($"NoiseController: dropped a held mode report; the radio came back to {mode} within the window ({why})");
                return;
            }
            long sinceRequest = _clock() - _modeRequestedAt;
            if (_group is { } now && now != g && _enteredSinceRequest && sinceRequest < ModeBounceWindowMs)
            {
                _heldMode = mode;
                int generation = ++_bounceGeneration;
                // Ends at the bound counted from the request, not a full window from this report.
                _bounceHold = _scheduler.After(TimeSpan.FromMilliseconds(ModeBounceWindowMs - sinceRequest), () => EndBounceHold(generation));
                System.Diagnostics.Trace.WriteLine($"NoiseController: held a mode report ({mode}) that moves the group again right after the radio answered the app's request ({why})");
                return;
            }
            EnterGroupCounted(mode);
        }

        private void EnterGroupCounted(string mode)
        {
            var before = _group;
            EnterGroup(mode, attaching: false);
            if (_group != before) _enteredSinceRequest = true;
        }

        /// <summary>A hold's timer: enters the held report if this hold is still the current one, and does nothing otherwise (F3).</summary>
        private void EndBounceHold(int generation)
        {
            if (generation != _bounceGeneration || _bounceHold == null)
            {
                System.Diagnostics.Trace.WriteLine("NoiseController: a superseded mode hold's timer arrived; ignored");
                return;
            }
            string? held = _heldMode;
            ReleaseBounceHold();
            if (held == null) return;
            System.Diagnostics.Trace.WriteLine($"NoiseController: a held mode report ({held}) stood until the bound after the request; entering it");
            EnterGroupCounted(held);
        }

        private void ReleaseBounceHold()
        {
            _bounceGeneration++;
            _bounceHold?.Dispose();
            _bounceHold = null;
            _heldMode = null;
        }

        private void EnterGroup(string mode, bool attaching)
        {
            // A restore, a starting point and NNR's model can all speak on one
            // mode change: one utterance, so none cuts another (#1110). And on a
            // mode change that utterance waits behind the mode word the mode path
            // has just said ("CW", "Mode CW selected"), so the operator hears the
            // mode they chose first and the noise sentence after it (#1117: it
            // interrupted, and cut the mode word at word 0 or 1). It is owned like
            // the other queued notices: retired once the slots it describes
            // change. Connect is not a mode change and is left as it was.
            using var oneUtterance = OneUtterance(attaching ? null : SpeechSubject.NoiseModeStart);
            var g = NoiseModeRules.GroupOf(mode);
            var old = _group;
            if (old == g) return;
            RetireHelperNotice("another mode group was entered");
            _group = g;
            KeepWhatRunsForVoice();
            var mem = Memory;
            var p = _pipeline();
            if (mem == null || p == null) return;

            // At connect nothing has been entered in this session, but the
            // slots hold what was saved, in the group the memory names (B6).
            // Coming back to that group is not a change of group: CW's own
            // NR2 tracking, saved as the current setting, stays CW's and is
            // never written over the voice one. A config from before the
            // group was recorded falls back to treating connect as no group.
            NoiseModeGroup? from = old ?? (attaching ? StoredGroup(mem) : null);
            if (from != null || g == NoiseModeGroup.Cw) SwapNr2Tracking(from, g, mem, p);
            var gm = mem.For(g);
            if (gm.Known)
            {
                string? instead = g == NoiseModeGroup.Voice ? VoiceStartFailedMeanwhile(gm, p) : null;
                RestoreGroup(g, gm, p);
                if (instead != null) SayAfter(instead, SpeechSubject.NoiseHelperState, VerbosityLevel.Critical);
            }
            else if (p.SpectralSlot.Enabled || p.NeuralSlot.Enabled) ApplyStartingPoint(g, "mode change", onlyNeural: false);
            else if (g == NoiseModeGroup.Digital)
            {
                // Digital's starting point is every computer engine off, which is
                // exactly what a visit with nothing on already is (#1126). So the
                // first visit is remembered, silently, as it found the slots:
                // nothing changed and nothing is said. Until then the group stayed
                // unknown, and the NEXT visit that had something on turned it off
                // with "First time in a digital mode", on the second visit. CW is
                // left as it was: its starting point switches NNR ON, which a visit
                // with the computer's noise reduction off must not do.
                gm.Known = true;
                Capture(gm, p);
            }
            if (g == NoiseModeGroup.Cw)
            {
                EnsureCwModel(speak: true);
                // A provisional CW model whose first figure arrived while CW's
                // model was not in force is looked at now (Sprint 49 Track K2).
                ReviewProvisionalCwModel("CW was entered");
            }
            else if (from == NoiseModeGroup.Cw) GiveBackVoiceModel(speak: true);
            KeepWhatRunsForVoice();   // again: it asks whether the slot is on, which the group has just decided
            mem.LastGroup = GroupWord(g);
            _persist();
        }

        private static NoiseModeGroup? StoredGroup(NoiseModeMemoryConfig mem) => mem.LastGroup switch
        {
            "voice" => NoiseModeGroup.Voice,
            "cw" => NoiseModeGroup.Cw,
            "digital" => NoiseModeGroup.Digital,
            _ => null,
        };

        private void RestoreGroup(NoiseModeGroup g, NoiseGroupMemory gm, RxAudioPipeline p)
        {
            var phrases = new List<string>();
            var changes = new List<NoiseJournalChange>();
            void Apply(PcDenoiseSlot slot, NoiseSlotMemory want)
            {
                string beforeId = slot.ChosenEngineId; bool beforeOn = slot.Enabled;
                if (want.EngineId.Length > 0 && want.EngineId != slot.ChosenEngineId && _catalog.Find(want.EngineId) is { Factory: not null })
                    slot.Select(want.EngineId, out _);
                slot.Enabled = want.On;
                if (beforeOn == slot.Enabled && (!slot.Enabled || beforeId == slot.ChosenEngineId)) return;
                if (beforeOn && beforeId != slot.ChosenEngineId && slot.Enabled)
                {
                    // A swap in an enabled slot: the engine pushed out is named
                    // and journalled too (repair round 1, #1018 item 2).
                    phrases.Add(L("audio.noise_surface.phrase_off", ("engine", NameOf(beforeId))));
                    phrases.Add(L("audio.noise_surface.phrase_on", ("engine", NameOf(slot.ChosenEngineId))));
                    changes.Add(new(slot.ChosenEngineId, "", "off", "on"));
                    changes.Add(new(beforeId, "", "on", "off"));
                }
                else if (slot.Enabled)
                {
                    phrases.Add(L("audio.noise_surface.phrase_on", ("engine", NameOf(slot.ChosenEngineId))));
                    changes.Add(new(slot.ChosenEngineId, "", "off", "on"));
                }
                else
                {
                    phrases.Add(L("audio.noise_surface.phrase_off", ("engine", NameOf(beforeId))));
                    changes.Add(new(beforeId, "", "on", "off"));
                }
            }
            Apply(p.SpectralSlot, gm.Spectral);
            Apply(p.NeuralSlot, gm.Neural);
            if (phrases.Count == 0) return;
            NoiseSettingsJournal.Record(new NoiseJournalEntry(NoiseJournalKind.ModeRestore, "mode change", true, changes));
            Say(L("audio.noise_surface.mode_restore", ("group", L(g switch { NoiseModeGroup.Cw => "audio.noise_surface.group.cw", NoiseModeGroup.Digital => "audio.noise_surface.group.digital", _ => "audio.noise_surface.group.voice" })),
                ("changes", string.Join(", ", phrases))), SpeechSubject.NoiseModeStart);
        }

        private static string GroupWord(NoiseModeGroup g) => g switch
        {
            NoiseModeGroup.Cw => "cw",
            NoiseModeGroup.Digital => "digital",
            _ => "voice",
        };

        /// <summary>
        /// A group's starting point, applied by JJ Flexible: voice, NNR (#1604;
        /// DeepFilterNet3, then RNNoise, where its helper cannot run), on the
        /// model and depth the slot holds, spectral off; CW, NNR
        /// on a CW model chosen by the measured rule, spectral off; digital,
        /// the computer's engines off (ruling 5, plan ruling 6). With
        /// <paramref name="onlyNeural"/> (the operator turned the neural slot
        /// on) the spectral slot is left as it is.
        /// </summary>
        private void ApplyStartingPoint(NoiseModeGroup g, string source, bool onlyNeural)
        {
            var p = _pipeline();
            var mem = Memory;
            if (p == null) return;
            RetireHelperNotice("a mode group's starting point was applied");
            var changes = new List<NoiseJournalChange>();
            if (!onlyNeural && p.SpectralSlot.Enabled)
            {
                changes.Add(new(p.SpectralSlot.ChosenEngineId, "", "on", "off"));
                p.SpectralSlot.Enabled = false;
            }
            string? sentence = null;
            string? replaced = null;
            (string From, string To, string Why)? startingModel = null;
            switch (g)
            {
                case NoiseModeGroup.Voice:
                {
                    // Leaving CW: NNR takes its voice model back first, so it is
                    // built once, on the model it will keep (#1604).
                    GiveBackVoiceModel(speak: false);
                    // The sentence of a fallback says which engines cannot run here:
                    // facts it states, recorded as they were decided (repair round 2, Codex).
                    if (VoiceStartingEngine(after: null) is not { } e) break;
                    SetVoiceStart(e.Id);
                    replaced = StartNeural(p, e, changes);
                    sentence = VoiceStartSentence(e, p.NeuralSlot);
                    break;
                }
                case NoiseModeGroup.Cw:
                {
                    if (_catalog.Find("nnr") is not { Factory: not null } e) break;
                    var (model, measured, fast, why) = ChooseCwModel("CW starting point");
                    string current = p.NeuralSlot.GetSetting("nnr", "model").Choice ?? "standard";
                    if (mem != null && !NoiseModeRules.IsCwModel(current)) mem.NnrVoiceModelOwed = current;
                    p.NeuralSlot.TrySetSetting("nnr", "model", new EngineSettingValue(0, model));
                    // Journalled after the starting point's own entry, with why
                    // (Sprint 49 Track N2): until then only the sentence said it.
                    if (current != model) startingModel = (current, model, why);
                    replaced = StartNeural(p, e, changes);
                    var reason = SafeAvailability(e);
                    // The refusal still leaves NNR in the slot, so the engine it
                    // pushed out is named (repair round 1, Codex's third finding).
                    // JJ Flexible chose NNR, not the operator, so nothing is said
                    // about their choice: what CW is left with is said (#1603). With
                    // the spectral engine still on (the slot turned on alone) that
                    // would be untrue, and the refusal stands by itself.
                    if (reason != Unavailability.None)
                    {
                        SpeakUnavailable(e, reason, kept: false, replaced: replaced);
                        if (!p.SpectralSlot.Enabled)
                            Say(L("audio.noise_surface.start_cw_none", ("engine", NameOf(e.Id))), SpeechSubject.NoiseModeStart);
                        break;
                    }
                    sentence = L(!measured ? "audio.noise_surface.start_cw_unmeasured"
                        : fast ? "audio.noise_surface.start_cw_fast" : "audio.noise_surface.start_cw_slow");
                    break;
                }
                default:
                    if (p.NeuralSlot.Enabled)
                    {
                        changes.Add(new(p.NeuralSlot.ChosenEngineId, "", "on", "off"));
                        p.NeuralSlot.Enabled = false;
                    }
                    if (changes.Count > 0) sentence = L("audio.noise_surface.start_digital");
                    break;
            }
            if (mem != null) { var gm = mem.For(g); gm.Known = true; Capture(gm, p); }
            NoiseSettingsJournal.Record(new NoiseJournalEntry(NoiseJournalKind.StartingPoint, source, true, changes, GroupWord(g)));
            if (startingModel is { } sm)
                NoiseSettingsJournal.Record(new NoiseJournalEntry(NoiseJournalKind.Model, source, true,
                    new[] { new NoiseJournalChange("nnr", "model", sm.From, sm.To) }, sm.Why));
            _persist();
            if (sentence != null) Say(WithReplaced(sentence, replaced), SpeechSubject.NoiseModeStart);
        }

        /// <summary>
        /// The engine JJ Flexible chose for voice, as long as nobody else has touched
        /// the neural slot and it has not processed yet (#1604). If it turns out not
        /// to start, the next one takes over (<see cref="VoiceStartFellBack"/>). It
        /// outlasts a visit to another mode group and a disconnect; anything the
        /// operator changes in the slot ends it (<see cref="OperatorChangedSlot"/>).
        /// </summary>
        private string? _voiceStart;

        private void SetVoiceStart(string? id) { _voiceStart = id; KeepWhatRunsForVoice(); }

        /// <summary>While the engine chosen for voice may still be replaced, what runs now is heard until its replacement is ready. In another mode group a failed start is that group's own, unless its slot is off.</summary>
        private void KeepWhatRunsForVoice()
        {
            if (_pipeline() is { NeuralSlot: { } slot })
                slot.KeepsRunningWhenAStartFails = _voiceStart != null && (CurrentGroup == NoiseModeGroup.Voice || !slot.Enabled);
        }

        /// <summary>The operator changed something of a receive slot, by any road: the engine, a setting, on or off, a favourite, a preset, Escape. In the neural slot what voice starts on is theirs from here.</summary>
        private void OperatorChangedSlot(PcDenoiseSlot slot)
        {
            if (slot.Family == DenoiseFamily.Neural && slot.Direction == DenoiseDirection.Receive) SetVoiceStart(null);
        }

        private static readonly string[] VoiceStartOrder = { "nnr", "deepfilternet3", "rnnoise" };

        /// <summary>
        /// The first engine of NNR, DeepFilterNet3 and RNNoise that can run here,
        /// of those after <paramref name="after"/> when that one has failed; null
        /// when none is left. Each one passed over is recorded as said to be unable
        /// to run.
        /// </summary>
        private DenoiseEngineEntry? VoiceStartingEngine(string? after)
        {
            foreach (string id in VoiceStartOrder.Skip(after == null ? 0 : Array.IndexOf(VoiceStartOrder, after) + 1))
            {
                if (_catalog.Find(id) is not { Factory: not null } e) continue;
                var why = id == VoiceStartOrder[^1] ? Unavailability.None : SafeAvailability(e);
                if (why == Unavailability.None) return e;
                NoteSaidCannotRun(id, why);
            }
            return null;
        }

        private string VoiceStartSentence(DenoiseEngineEntry e, PcDenoiseSlot slot)
        {
            string Value(string setting) => ValueText(Levers(e.Id, true).First(l => l.Key == setting));
            if (e.Id == "deepfilternet3") return L("audio.noise_surface.start_voice", ("limit", Value("attenuation_limit_db")));
            if (e.Id != "nnr") return L("audio.noise_surface.start_voice_rnnoise");
            string sentence = L("audio.noise_surface.start_voice_nnr", ("depth", Value("mask_floor_db")));
            // Until the helper has NNR ready the slot goes on with the engine it was
            // running, so the change the operator hears a moment later is explained.
            string heard = slot.RunningEngineId;
            if (Chatty && heard.Length > 0 && heard != e.Id)
                sentence += " " + L("audio.noise_surface.start_voice_until_ready", ("other", NameOf(heard)), ("engine", NameOf(e.Id)));
            return sentence;
        }

        /// <summary>
        /// The engine chosen for voice could not be started: the next one that can run
        /// takes the slot, and the operator is told, in place of being left with
        /// unprocessed audio by a choice they never made. RNNoise is the last. True
        /// when it was handled here. With the slot off in another mode group nothing is
        /// heard of it: coming back to voice does it (<see cref="VoiceStartFailedMeanwhile"/>).
        /// </summary>
        private bool VoiceStartFellBack(DenoiseSelectionResult result)
        {
            if (_voiceStart is not { } failed || result.EngineId != failed || _pipeline() is not { } p) return false;
            if (VoiceStartingEngine(after: failed) is not { } e) { SetVoiceStart(null); return false; }
            if (CurrentGroup != NoiseModeGroup.Voice) return !p.NeuralSlot.Enabled;
            RetireHelperNotice("the voice starting point's engine could not start", slot: DenoiseFamily.Neural);
            var changes = new List<NoiseJournalChange>();
            SetVoiceStart(e.Id);
            StartNeural(p, e, changes);
            RememberModeState();
            NoiseSettingsJournal.Record(new NoiseJournalEntry(NoiseJournalKind.StartingPoint, NameOf(failed) + " could not start", true, changes, GroupWord(NoiseModeGroup.Voice)));
            _persist();
            SayAfter(VoiceFellBackSentence(failed, e), SpeechSubject.NoiseHelperState, VerbosityLevel.Critical);
            return true;
        }

        private string VoiceFellBackSentence(string failed, DenoiseEngineEntry e) =>
            L("audio.noise_surface.start_voice_fell_back", ("engine", NameOf(failed)), ("other", NameOf(e.Id)));

        /// <summary>
        /// Coming back to voice when the engine chosen for it has failed in another
        /// group: that failure has been told of and will not come again, so voice
        /// remembers the next engine before it is put back. Returns what to say.
        /// </summary>
        private string? VoiceStartFailedMeanwhile(NoiseGroupMemory gm, RxAudioPipeline p)
        {
            if (_voiceStart is not { } failed || !gm.Neural.On || gm.Neural.EngineId != failed
                || p.NeuralSlot.ChosenEngineId != failed || p.NeuralSlot.ChoiceFailure == null
                || VoiceStartingEngine(after: failed) is not { } e) return null;
            gm.Neural = new NoiseSlotMemory { On = true, EngineId = e.Id };
            SetVoiceStart(e.Id);
            return VoiceFellBackSentence(failed, e);
        }

        /// <summary>
        /// Put a starting point's engine in the neural slot and turn it on.
        /// Returns the engine it pushed out of an enabled slot, if any, which is
        /// journalled in the same entry as "on -> off" after the new engine's
        /// "off -> on", as every other swap is (repair round 1, #1018 item 2).
        /// </summary>
        private string? StartNeural(RxAudioPipeline p, DenoiseEngineEntry e, List<NoiseJournalChange> changes)
        {
            string before = p.NeuralSlot.Enabled ? p.NeuralSlot.ChosenEngineId : "";
            p.NeuralSlot.Select(e.Id, out _);
            p.NeuralSlot.Enabled = true;
            Current = e.Id; CurrentLeverIndex = 0;
            if (before == e.Id) return null;
            changes.Add(new(e.Id, "", "off", "on"));
            if (before.Length == 0) return null;
            changes.Add(new(before, "", "on", "off"));
            return before;
        }

        private static void Capture(NoiseGroupMemory gm, RxAudioPipeline p)
        {
            gm.Spectral = new NoiseSlotMemory { On = p.SpectralSlot.Enabled, EngineId = p.SpectralSlot.ChosenEngineId };
            gm.Neural = new NoiseSlotMemory { On = p.NeuralSlot.Enabled, EngineId = p.NeuralSlot.ChosenEngineId };
        }

        /// <summary>The current group remembers the slots as they are now: called after every operator change to a computer slot.</summary>
        private void RememberModeState()
        {
            if (Memory is not { } mem || _pipeline() is not { } p) return;
            var gm = mem.For(CurrentGroup);
            gm.Known = true;
            Capture(gm, p);
        }

        /// <summary>
        /// NR2's noise tracking is the one engine setting that depends on the
        /// mode (S17): CW keeps its own, Steady until the operator chooses
        /// another; every other mode shares the app-wide one.
        /// </summary>
        private void SwapNr2Tracking(NoiseModeGroup? old, NoiseModeGroup now, NoiseModeMemoryConfig mem, RxAudioPipeline p)
        {
            if (_catalog.Find("nr2") == null) return;
            string current;
            try { current = p.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice ?? ""; }
            catch (ArgumentException) { return; }
            if (now == NoiseModeGroup.Cw && old != NoiseModeGroup.Cw)
            {
                mem.Nr2OtherTracking = current;
                string cw = mem.Nr2CwTracking.Length > 0 ? mem.Nr2CwTracking : NoiseModeRules.Nr2CwTrackingDefault;
                mem.Nr2CwTracking = cw;
                p.SpectralSlot.TrySetSetting("nr2", "noise_estimator", new EngineSettingValue(0, cw));
            }
            else if (old == NoiseModeGroup.Cw && now != NoiseModeGroup.Cw)
            {
                mem.Nr2CwTracking = current;
                if (mem.Nr2OtherTracking.Length > 0)
                    p.SpectralSlot.TrySetSetting("nr2", "noise_estimator", new EngineSettingValue(0, mem.Nr2OtherTracking));
            }
        }

        private void RememberNr2Tracking()
        {
            if (Memory is not { } mem || _pipeline() is not { } p) return;
            string current = p.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice ?? "";
            if (CurrentGroup == NoiseModeGroup.Cw) mem.Nr2CwTracking = current; else mem.Nr2OtherTracking = current;
        }

        private void AfterSettingChanged(DenoiseEngineEntry e, EngineSettingDescriptor d, EngineSettingValue value)
        {
            if (e.Id == "nr2" && d.Name == "noise_estimator") RememberNr2Tracking();
            if (e.Id == "nnr" && d.Name == "model" && Memory is { } mem && CurrentGroup != NoiseModeGroup.Cw)
                mem.NnrVoiceModelOwed = ""; // an operator's own choice outside CW is not owed back
            if (e.Id == "nnr" && d.Name == "model" && CurrentGroup == NoiseModeGroup.Cw)
                OperatorChoseCwModel("the operator set NNR's model");
        }

        /// <summary>
        /// A model arriving by any road (a favourite, the brackets, a preset,
        /// Escape), set under the mode's rule (repair round 1, B4).
        /// </summary>
        private void SetModelQuietly(DenoiseEngineEntry e, PcDenoiseSlot slot, string model, string source)
        {
            if (!e.Settings.Any(d => d.Name == "model")) return;
            OperatorChangedSlot(slot);
            // A CW model brought in CW by the operator's own road (a favourite,
            // the brackets, a preset, Escape) is the operator's choice of CW's
            // model: never looked at again (Sprint 49 Track K2, X1).
            if (e.Id == "nnr" && CurrentGroup == NoiseModeGroup.Cw && NoiseModeRules.IsCwModel(model))
                OperatorChoseCwModel(source);
            string admitted = AdmitModel(e, model, source);
            // The model is a rebuild setting: setting the one already held
            // would rebuild the engine for nothing.
            if (slot.GetSetting(e.Id, "model").Choice != admitted)
                slot.TrySetSetting(e.Id, "model", new EngineSettingValue(0, admitted));
        }

        /// <summary>
        /// The model an engine may take in the current mode. In CW, NNR offers
        /// only its CW models (ruled 2026-11-04 20:23), so a voice model
        /// becomes the CW model the measured rule picks, and the voice model is
        /// owed back on leaving CW, exactly as entering CW does. Every road a
        /// model enters by asks this, before anything is built (B4): the
        /// favourite stays in the list, and in CW it lands on the CW model.
        /// Journalled under <paramref name="source"/>, the road the model came by
        /// (a favourite, a preset, Escape), after that road's own entry (#1118).
        /// </summary>
        private string AdmitModel(DenoiseEngineEntry e, string model, string source)
        {
            if (e.Id != "nnr" || CurrentGroup != NoiseModeGroup.Cw || NoiseModeRules.IsCwModel(model)) return model;
            var (cw, _, _, why) = ChooseCwModel(source);
            if (Memory is { } mem) mem.NnrVoiceModelOwed = model;
            JournalModelAdmission(source, e.Id, model, cw, why);
            return cw;
        }

        /// <summary>
        /// Settings about to be put back on a slot (a preset, Escape), under
        /// the mode's rule, BEFORE the slot builds anything (B4). When NNR is
        /// the engine the slot will run in CW, a voice model in its record, or
        /// one it holds now with no record to replace it, becomes the CW model.
        /// The records themselves are never changed: a preset keeps the voice
        /// model it was saved with, for the next time it is applied in voice.
        /// </summary>
        private IReadOnlyList<Radios.DenoiseEngineSettings> AdmitForMode(PcDenoiseSlot slot, IReadOnlyList<Radios.DenoiseEngineSettings> records, string target, string source)
        {
            if (target != "nnr" || CurrentGroup != NoiseModeGroup.Cw || _catalog.Find("nnr") is not { } e || e.Family != slot.Family
                || e.Settings.FirstOrDefault(d => d.Name == "model") is not { } modelSetting) return records;
            var record = records.LastOrDefault(r => r.EngineId == "nnr");
            if (record == null)
            {
                string now = slot.GetSetting("nnr", "model").Choice ?? "";
                string admitted = AdmitModel(e, now, source);
                if (admitted != now) slot.TrySetSetting("nnr", "model", new EngineSettingValue(0, admitted));
                return records;
            }
            string stored = record.Values.LastOrDefault(v => v.Name == "model")?.Choice ?? modelSetting.Default.Choice ?? "";
            if (NoiseModeRules.IsCwModel(stored)) OperatorChoseCwModel(source);   // a CW model the record itself carries (Track K2)
            string model = AdmitModel(e, stored, source);
            if (model == stored) return records;
            var copy = new Radios.DenoiseEngineSettings
            {
                EngineId = record.EngineId, Direction = record.Direction, Strength = record.Strength,
                Values = record.Values.Where(v => v.Name != "model")
                    .Select(v => new Radios.DenoiseNamedValue { Name = v.Name, Number = v.Number, Choice = v.Choice })
                    .Append(new Radios.DenoiseNamedValue { Name = "model", Choice = model }).ToList(),
            };
            return records.Select(r => ReferenceEquals(r, record) ? copy : r).ToList();
        }

        /// <summary>
        /// Choosing an engine applies the mode's rules first: NNR in CW takes a CW
        /// model. Returns the CW model it switched to, or null; the caller says it
        /// after the switch's own sentence (<see cref="SpeakCwModel"/>, #1110), and
        /// the journal records it under the choice's own road, after the switch
        /// (#1118: it read "from mode change", before the switch).
        /// </summary>
        private string? ApplyModeRulesForChoice(DenoiseEngineEntry e, PcDenoiseSlot slot, string source) =>
            e.Id == "nnr" && CurrentGroup == NoiseModeGroup.Cw ? EnsureCwModel(speak: false, choosing: true, source: source) : null;

        /// <summary>
        /// In CW, NNR offers only its CW models: a stored voice model swaps to the
        /// CW model the measured rule picks, and is owed back on leaving CW.
        /// Returns the CW model it switched to, or null when nothing changed.
        /// Journalled under <paramref name="source"/>: a mode change, or the road
        /// an engine was chosen by.
        /// </summary>
        private string? EnsureCwModel(bool speak, bool choosing = false, string source = "mode change")
        {
            var p = _pipeline();
            if (p == null || _catalog.Find("nnr") == null) return null;
            if (p.NeuralSlot.ChosenEngineId != "nnr" && !choosing) return null;
            string current = p.NeuralSlot.GetSetting("nnr", "model").Choice ?? "standard";
            if (NoiseModeRules.IsCwModel(current)) return null;
            var (model, _, _, why) = ChooseCwModel(source);
            if (Memory is { } mem) mem.NnrVoiceModelOwed = current;
            p.NeuralSlot.TrySetSetting("nnr", "model", new EngineSettingValue(0, model));
            JournalModelAdmission(source, "nnr", current, model, why);
            if (speak && (p.NeuralSlot.Enabled || choosing)) SpeakCwModel(model);
            return model;
        }

        private void SpeakCwModel(string model) =>
            Say(L("audio.noise_surface.cw_model", ("model", ModelName(model))), SpeechSubject.NoiseModeStart);

        private void GiveBackVoiceModel(bool speak)
        {
            var p = _pipeline();
            if (p == null || Memory is not { } mem || mem.NnrVoiceModelOwed.Length == 0 || _catalog.Find("nnr") == null) return;
            string owed = mem.NnrVoiceModelOwed;
            mem.NnrVoiceModelOwed = "";
            string current = p.NeuralSlot.GetSetting("nnr", "model").Choice ?? "";
            if (!NoiseModeRules.IsCwModel(current)) return;
            p.NeuralSlot.TrySetSetting("nnr", "model", new EngineSettingValue(0, owed));
            NoiseSettingsJournal.Record(NoiseJournalKind.Model, "mode change", "nnr", "model", current, owed, byJjFlexible: true);
            if (speak && p.NeuralSlot.Enabled && p.NeuralSlot.ChosenEngineId == "nnr")
                Say(L("audio.noise_surface.voice_model_back", ("model", ModelName(owed))), SpeechSubject.NoiseModeStart);
        }

        /// <summary>
        /// A model's spoken name, from whichever engine offers it: NNR's models
        /// and, since #1019, RNNoise's (option names are distinct across engines,
        /// so the first match is the only one). A name no engine offers is said as
        /// it stands.
        /// </summary>
        private string ModelName(string model) =>
            _catalog.Entries.SelectMany(e => e.Settings).Where(d => d.Name == "model" && d.Options != null)
                .SelectMany(d => d.Options!).Concat(DenoiseEngineCatalog.NnrMirror[0].Options!)
                .FirstOrDefault(o => o.Name == model) is { } o ? Lexicon.Get(o.LabelKey) : model;
    }
}
