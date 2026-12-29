using System;
using System.Linq;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    /// <summary>
    /// The noise controller's part of NVIDIA noise reduction (#768): what a
    /// press says when the engine could not run the last time anybody looked,
    /// the offer to open NVIDIA's page, the delay said once it runs, the reason
    /// said when it stops, and the refusal on a computer that cannot run it.
    /// </summary>
    public sealed partial class NoiseController
    {
        /// <summary>What is owed and has been said about it in one direction; each has its own press, engine and slot.</summary>
        private sealed class NvidiaSide
        {
            public required DenoiseDirection Direction { get; init; }
            public bool Transmit => Direction == DenoiseDirection.Transmit;
            /// <summary>A press is answered by a look still to come: a slot's failure until then says nothing of its own.</summary>
            public bool LookOwesAnswer;
            /// <summary>Which press asked for the newest look; an older look's answer is dropped.</summary>
            public long LookAsked;
            /// <summary>The reason already said for the present choice, so its slot's failure does not say it twice.</summary>
            public Unavailability ReasonSaid = Unavailability.None;
            /// <summary>The present choice was a press that turned the engine on, so NVIDIA's page may be offered, once.</summary>
            public bool PageOfferOwed;
            /// <summary>The present choice was spoken, so its delay is said, once, when the engine runs and it is known.</summary>
            public bool DelayOwed;
            /// <summary>The engine said to be running in its place while the card is away; null once NVIDIA noise reduction has been said to be back, or was chosen anew.</summary>
            public string? StandInSaid;
            /// <summary>The press that waits for the first look at the computer, or null (<see cref="WaitsForFirstLook"/>).</summary>
            public object? WaitingPress;
            /// <summary>Transmit only: when the press whose answer waits takes effect.</summary>
            public TxChangeResult Timing = TxChangeResult.Now;
        }
        private readonly NvidiaSide _nvRx = new() { Direction = DenoiseDirection.Receive }, _nvTx = new() { Direction = DenoiseDirection.Transmit };
        private NvidiaSide Nv(DenoiseDirection direction) => direction == DenoiseDirection.Transmit ? _nvTx : _nvRx;

        /// <summary>The window that offers the page is open; there is one, whichever direction asked.</summary>
        private bool _asking;
        /// <summary>How the offer is made: the app's window, unless a test gives its own.</summary>
        internal NvidiaPageOffer.Offer? PageOffer { get; set; }

        // ── On a computer that cannot run it (ruled 2026-12-28) ──

        /// <summary>What keeps it from running now, for a surface that has to follow it; the same in both directions.</summary>
        internal Unavailability CardReason => _catalog.Find(NvidiaRuntime.EngineId) is { } e ? SafeAvailability(e) : Unavailability.None;

        private bool NotOnThisComputer(DenoiseEngineEntry e) => e.NotOnThisComputer?.Invoke(SafeAvailability(e)) == true;

        /// <summary>
        /// The operator asked for an engine, or one of its controls, that this
        /// computer cannot run whatever he does: say why, and change nothing. True
        /// when it was refused. What Home still showed as being chosen is forgotten,
        /// so it is not refused a second time when that settles. The computer is
        /// looked at once more, in case a card came and nobody was told. A surface
        /// whose control says its own state (<see cref="Quietly"/>) cannot say this,
        /// so it is said for that one too.
        /// </summary>
        private bool RefuseNotHere(DenoiseEngineEntry e, DenoiseDirection direction, bool speak = true)
        {
            if (!NotOnThisComputer(e)) return false;
            if (e.Family is { } family)
            {
                bool transmit = direction == DenoiseDirection.Transmit;
                if ((transmit ? _txPendingChoice : _pendingChoice).TryGetValue(family, out var pending) && pending == e.Id)
                {
                    if (transmit) CancelTransmitSettle(family); else CancelSettle(family);
                }
            }
            if (speak)
            {
                int quiet = _quiet;
                _quiet = 0;
                try
                {
                    Say(UnavailableSentence(e, SafeAvailability(e), kept: false, replaced: null, direction),
                        direction == DenoiseDirection.Transmit ? SpeechSubject.TransmitNoiseUnavailable : SpeechSubject.NoiseUnavailable);
                }
                finally { _quiet = quiet; }
            }
            e.LookAgain?.Invoke(() => { });
            return true;
        }

        /// <summary>
        /// An engine was asked for before anybody knows whether this computer can run
        /// it: true, and then nothing changes and nothing is said until that is known,
        /// when <paramref name="press"/> is done as if it were made then. A newer choice
        /// in the same slot, or in the list it came from, wins
        /// (<see cref="DropWaitingPress"/>), and the same press again is still one press.
        /// Asked before the arrows, or the engine that runs, are touched.
        /// </summary>
        /// <param name="shown">A field shows the choice, and goes on showing it.</param>
        private bool WaitsForFirstLook(DenoiseEngineEntry e, DenoiseDirection direction, Action press, bool shown = false)
        {
            var side = Nv(direction);
            object mine = new();
            long epoch = _cursorEpoch;
            if (e.AfterFirstLook?.Invoke(() => _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (!ReferenceEquals(side.WaitingPress, mine)) return;
                    side.WaitingPress = null;
                    // The arrows stay where they have been put since.
                    var (stay, at, atDirection, atLever) = (epoch != _cursorEpoch, _current, _currentDirection, CurrentLeverIndex);
                    press();
                    if (stay) (_current, _currentDirection, CurrentLeverIndex) = (at, atDirection, atLever);
                })) != true) return false;
            if (!shown && e.Family is { } family)
            {
                if (side.Transmit) CancelTransmitSettle(family); else CancelSettle(family);
            }
            side.WaitingPress = mine;
            return true;
        }

        /// <summary>The operator chose again: the press that waits is not made, and its field shows what the slot holds.</summary>
        private void DropWaitingPress(DenoiseDirection direction)
        {
            var side = Nv(direction);
            if (side.WaitingPress == null) return;
            side.WaitingPress = null;
            var shown = side.Transmit ? _txPendingChoice : _pendingChoice;
            foreach (var family in shown.Where(p => p.Value == NvidiaRuntime.EngineId).Select(p => p.Key).ToList()) shown.Remove(family);
        }

        /// <summary>A press of this engine's key waits, so the layer's arrows are not its yet.</summary>
        internal bool PressWaits(string id, DenoiseDirection direction) => id == NvidiaRuntime.EngineId && Nv(direction).WaitingPress != null;

        /// <summary>
        /// The operator turned on an engine whose computer is looked at again
        /// each time (<see cref="DenoiseEngineEntry.LookAgain"/>). Called before
        /// the slot is told, so the engine it builds is not refused for a
        /// failure trying again may put right.
        /// </summary>
        /// <returns>
        /// True when the press's own answer waits for the look: the last one found
        /// a reason, and the operator may have put it right since, so saying the
        /// old one could be untrue. With no reason known the press is answered at
        /// once, as for any engine; if the look then finds one, the slot's failure
        /// says it.
        /// </returns>
        private bool LookAgainFor(DenoiseEngineEntry e, bool speak, string? replaced, bool mayOffer, DenoiseDirection direction)
        {
            var side = Nv(direction);
            if (e.LookAgain is not { } look) return false;
            bool answerWaits = speak && _quiet == 0 && SafeAvailability(e) != Unavailability.None;
            long asked = ++side.LookAsked;
            side.ReasonSaid = Unavailability.None;
            side.StandInSaid = null;
            bool spoken = speak && _quiet == 0;
            side.PageOfferOwed = mayOffer && spoken;
            // As for the other engines, whose delay is part of the sentence that
            // says they are on: not while PC audio is off, and not when the operator
            // has switched off what is said when one engine takes over from another.
            // Neither concerns transmit.
            side.DelayOwed = spoken && (side.Transmit || (_radio() is not { PcAudioOn: false } && (replaced == null || _config()?.NoiseSwitchSpeech != false)));
            side.LookOwesAnswer = answerWaits;
            look(() =>
            {
                if (!spoken) return;
                // On the look's own thread: the rest belongs to the UI's.
                _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (asked != side.LookAsked) return;
                    side.LookOwesAnswer = false;
                    if (!StillChosen(e, side)) return; // turned off again, or replaced
                    if (!answerWaits)
                    {
                        // The press was answered. A reason found now is said now, not
                        // when a slot next tries, which with PC audio off can be hours
                        // later; with none there is nothing to offer.
                        if (SafeAvailability(e) == Unavailability.None) side.PageOfferOwed = false;
                        else SayReason(e, side);
                        return;
                    }
                    if (OfferPage(e, replaced, side)) return;
                    using (OneUtterance())
                    {
                        if (side.Transmit) SpeakTransmitOn(e, replaced, side.Timing);
                        else SpeakComputerOn(e, replaced);
                    }
                    SayNvidiaDelay(side);
                    SayStandIn(side); // it may have started while the answer was owed
                });
            });
            return answerWaits;
        }

        private bool StillChosen(DenoiseEngineEntry e, NvidiaSide side) =>
            side.Transmit ? TransmitIsOn(e.Id) : SlotFor(e) is { Enabled: true } slot && slot.ChosenEngineId == e.Id;

        /// <summary>
        /// The operator, a preset, a mode or a disconnect changed the computer's
        /// noise engines after the press that chose NVIDIA noise reduction: nothing
        /// is answered, offered or added to that press any more, however late the
        /// look at the computer ends or the engine starts or fails.
        /// </summary>
        /// <param name="slot">The one slot the operator changed, or null for all: after a press in the other slot this one's is still answered.</param>
        private void ForgetNvidiaPress(DenoiseFamily? slot, DenoiseDirection direction)
        {
            var side = Nv(direction);
            side.PageOfferOwed = false;
            side.DelayOwed = false;
            if (slot is { } one && one != _catalog.Find(NvidiaRuntime.EngineId)?.Family) return;
            side.LookOwesAnswer = false;
            side.LookAsked++;
            side.ReasonSaid = Unavailability.None; // it was the reason for a choice that is over
            DropWaitingPress(direction);
        }

        /// <summary>A slot says an engine processes: when it is NVIDIA noise reduction it needs no offer, and its delay is known now.</summary>
        private void SayNvidiaStarted(DenoiseSelectionResult result)
        {
            if (result.EngineId != NvidiaRuntime.EngineId) return;
            var side = Nv(result.Direction);
            side.PageOfferOwed = false;
            if (result.StandIn != null) { side.DelayOwed = false; SayStandIn(side); return; }
            side.ReasonSaid = Unavailability.None; // it runs: a later failure is news again
            if (side.StandInSaid is { } other)
            {
                side.StandInSaid = null;
                if (_catalog.Find(NvidiaRuntime.EngineId) is { } e && StillChosen(e, side))
                    SayAfter(L("audio.noise_surface.stand_in_ended", ("engine", NvidiaName(e, side)), ("other", NameOf(other))), NvidiaSubject(side));
            }
            SayNvidiaDelay(side);
        }

        /// <summary>
        /// A transmit slot's result (<see cref="TxAudioConditioning.SelectionResult"/>).
        /// Only NVIDIA noise reduction says anything here: that its card went or
        /// came back, or why it could not start. What an over lost while it was on
        /// the air is the fallback notice's, already given.
        /// </summary>
        private void OnTransmitSelectionResult(DenoiseSelectionResult result)
        {
            if (result.EngineId != NvidiaRuntime.EngineId) return;
            if (result.Processing) SayNvidiaStarted(result);
            else if (result.SlotStopped && !SayWhyNvidiaStopped(_nvTx) && _catalog.Find(result.EngineId) is { } e && StillChosen(e, _nvTx)) SayItFailed(e, _nvTx);
        }

        private string NvidiaName(DenoiseEngineEntry e, NvidiaSide side) => side.Transmit ? TxName(e.Id) : Lexicon.Get(e.LabelKey);
        private static string NvidiaSubject(NvidiaSide side) => side.Transmit ? SpeechSubject.TransmitNoiseFallback : SpeechSubject.NoiseHelperState;

        /// <summary>
        /// The card is away and another engine runs in its place: said once for
        /// as long as that lasts, and again when the operator chooses NVIDIA noise
        /// reduction anew. A press's own answer comes first.
        /// </summary>
        private void SayStandIn(NvidiaSide side)
        {
            if (side.LookOwesAnswer || _catalog.Find(NvidiaRuntime.EngineId) is not { } e || !StillChosen(e, side)
                || SlotFor(e, side.Direction)?.StandInEngineId is not { Length: > 0 } other || other == side.StandInSaid) return;
            side.StandInSaid = other;
            SayAfter(L("audio.noise_surface.stand_in_started", ("engine", NvidiaName(e, side)), ("other", NameOf(other))), NvidiaSubject(side), VerbosityLevel.Critical);
        }

        /// <summary>
        /// How much it delays the audio, which the press could not say: only this
        /// computer can tell, and only once it runs. Said under the same setting as
        /// the other engines' ("Say delays when choosing an engine") and at the same
        /// verbosity, after whatever is being said, and never written to the log or
        /// the transcript.
        /// </summary>
        private void SayNvidiaDelay(NvidiaSide side)
        {
            if (!side.DelayOwed || side.LookOwesAnswer) return; // the press's own answer comes first
            if (_catalog.Find(NvidiaRuntime.EngineId) is not { } e || !StillChosen(e, side) || !HasDelay(e.Id, out int? ms, side.Direction) || ms is not int known) return;
            side.DelayOwed = false;
            // Each direction says it from the verbosity the other engines' delay is said from.
            if (_speaker.Verbosity < (side.Transmit ? VerbosityLevel.Terse : VerbosityLevel.Chatty) || _config()?.NoiseSayDelays == false) return;
            string name = NvidiaName(e, side) + ". ";
            string words = name + L(!side.Transmit ? "audio.noise_surface.delay_clause"
                : Chatty ? "audio.noise_surface.tx.delay_clause" : "audio.noise_surface.tx.delay_clause_short", ("ms", known));
            JJTrace.WithheldText.Withhold(words, name.Length, name + "(" + EngineTimings.Note + ")");
            SayAfter(words, NvidiaSubject(side), side.Transmit ? VerbosityLevel.Terse : VerbosityLevel.Chatty);
        }

        /// <summary>
        /// The slot says NVIDIA noise reduction could not start or has stopped.
        /// True when that is dealt with here: the true reason is said, or was
        /// already. False leaves the sentence every engine has for a start that
        /// failed, which is all there is to say when it is only that.
        /// </summary>
        private bool SayWhyNvidiaStopped(NvidiaSide side)
        {
            if (_catalog.Find(NvidiaRuntime.EngineId) is not { } e) return false;
            side.DelayOwed = false;
            if (side.LookOwesAnswer) return true;
            // The computer is still being looked at for a truer reason: say it when that has ended.
            long asked = side.LookAsked;
            if (e.AfterLook?.Invoke(() => _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (asked == side.LookAsked && StillChosen(e, side) && !SayReason(e, side)) SayItFailed(e, side);
                })) == true) return true;
            // A transmit slot that is off has nothing to say; receive's holds its own back.
            return (side.Transmit && !StillChosen(e, side)) || SayReason(e, side);
        }

        /// <summary>It failed, and there is no more to say than that: receive has a sentence for it, and transmit says which engine cannot start.</summary>
        private void SayItFailed(DenoiseEngineEntry e, NvidiaSide side)
        {
            if (!side.Transmit) { SayStartFailed(); return; }
            if (side.ReasonSaid == Unavailability.InitFailed) return;
            side.ReasonSaid = Unavailability.InitFailed;
            SayAfter(UnavailableSentence(e, Unavailability.InitFailed, kept: true, replaced: null, DenoiseDirection.Transmit), NvidiaSubject(side), VerbosityLevel.Critical);
        }

        /// <summary>Say what keeps it from running, or offer the page that mends it. False when there is no more to say than that it failed.</summary>
        private bool SayReason(DenoiseEngineEntry e, NvidiaSide side)
        {
            var reason = SafeAvailability(e);
            if (reason != Unavailability.None && reason == side.ReasonSaid) return true;
            if (reason is Unavailability.None or Unavailability.InitFailed) return false;
            if (OfferPage(e, replaced: null, side)) return true;
            side.ReasonSaid = reason;
            SayAfter(UnavailableSentence(e, reason, kept: true, replaced: null, side.Direction), NvidiaSubject(side), VerbosityLevel.Critical);
            return true;
        }

        /// <summary>
        /// Offer NVIDIA's page, when a press turned the engine on and what keeps
        /// it from running is something from that page. The reason is the first
        /// thing in the window rather than a sentence before it, which the window
        /// opening would cut short. Never while transmitting, and never for a
        /// choice made by moving through a list.
        /// </summary>
        /// <returns>False when nothing was offered, and the reason is still to be said.</returns>
        private bool OfferPage(DenoiseEngineEntry e, string? replaced, NvidiaSide side)
        {
            bool owed = side.PageOfferOwed;
            side.PageOfferOwed = false;
            var reason = SafeAvailability(e);
            if (!owed || _asking || reason is not (Unavailability.RuntimeMissing or Unavailability.RuntimeTooOld or Unavailability.DriverTooOld)) return false;
            if (_radio() is { Transmitting: true }) return false;
            side.ReasonSaid = reason;
            _asking = true;
            NvidiaPageAnswer answer;
            try
            {
                answer = (PageOffer ?? NvidiaPageOffer.App)(
                    UnavailableSentence(e, reason, kept: true, replaced, side.Direction),
                    () => _radio() is { Transmitting: true });
            }
            finally { _asking = false; }
            string text = Lexicon.Get(answer switch
            {
                NvidiaPageAnswer.Opened => "audio.noise_offer.nvidia.opened",
                NvidiaPageAnswer.NotWhileTransmitting => "audio.noise_offer.nvidia.transmitting",
                NvidiaPageAnswer.CouldNotOpen => "audio.noise_offer.nvidia.browser_failed",
                _ => "audio.noise_offer.nvidia.declined",
            });
            void SayIt() => Say(text, side.Transmit ? SpeechSubject.TransmitNoiseUnavailable : SpeechSubject.NoiseUnavailable);
            if (AfterWindowSettles is { } later) later(SayIt); else SayIt();
            return true;
        }
    }
}
