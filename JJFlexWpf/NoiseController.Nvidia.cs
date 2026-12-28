using System;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    /// <summary>
    /// The noise controller's part of NVIDIA noise reduction (#768): what a
    /// press says when the engine could not run the last time anybody looked,
    /// the offer to open NVIDIA's page, the delay said once it runs, and the
    /// reason said when it stops.
    /// </summary>
    public sealed partial class NoiseController
    {
        /// <summary>A press is answered by a look still to come: a slot's failure until then says nothing of its own.</summary>
        private bool _lookOwesAnswer;
        /// <summary>Which press asked for the newest look; an older look's answer is dropped.</summary>
        private long _lookAsked;
        /// <summary>The reason already said for the present choice, so its slot's failure does not say it twice.</summary>
        private Unavailability _reasonSaid = Unavailability.None;
        /// <summary>The present choice was a press that turned the engine on, so NVIDIA's page may be offered, once.</summary>
        private bool _pageOfferOwed;
        /// <summary>The present choice was spoken, so its delay is said, once, when the engine runs and it is known.</summary>
        private bool _delayOwed;
        private bool _asking;
        /// <summary>The engine said to be running in its place while the card is away; null once NVIDIA noise reduction has been said to be back, or was chosen anew.</summary>
        private string? _standInSaid;

        /// <summary>How the offer is made: the app's window, unless a test gives its own.</summary>
        internal NvidiaPageOffer.Offer? PageOffer { get; set; }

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
        private bool LookAgainFor(DenoiseEngineEntry e, bool speak, string? replaced, bool mayOffer)
        {
            if (e.LookAgain is not { } look) return false;
            bool answerWaits = speak && _quiet == 0 && SafeAvailability(e) != Unavailability.None;
            long asked = ++_lookAsked;
            _reasonSaid = Unavailability.None;
            _standInSaid = null;
            bool spoken = speak && _quiet == 0;
            _pageOfferOwed = mayOffer && spoken;
            // As for the other engines, whose delay is part of the sentence that
            // says they are on: not while PC audio is off, and not when the operator
            // has switched off what is said when one engine takes over from another.
            _delayOwed = spoken && _radio() is not { PcAudioOn: false } && (replaced == null || _config()?.NoiseSwitchSpeech != false);
            _lookOwesAnswer = answerWaits;
            look(() =>
            {
                if (!spoken) return;
                // On the look's own thread: the rest belongs to the UI's.
                _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (asked != _lookAsked) return;
                    _lookOwesAnswer = false;
                    if (!StillChosen(e)) return; // turned off again, or replaced
                    if (!answerWaits)
                    {
                        // The press was answered. A reason found now is said now, not
                        // when a slot next tries, which with PC audio off can be hours
                        // later; with none there is nothing to offer.
                        if (SafeAvailability(e) == Unavailability.None) _pageOfferOwed = false;
                        else SayReason(e);
                        return;
                    }
                    if (OfferPage(e, replaced)) return;
                    using (OneUtterance()) SpeakComputerOn(e, replaced);
                    SayNvidiaDelay();
                    SayStandIn(); // it may have started while the answer was owed
                });
            });
            return answerWaits;
        }

        private bool StillChosen(DenoiseEngineEntry e) => SlotFor(e) is { Enabled: true } slot && slot.ChosenEngineId == e.Id;

        /// <summary>
        /// The operator, a preset, a mode or a disconnect changed the computer's
        /// noise engines after the press that chose NVIDIA noise reduction: nothing
        /// is answered, offered or added to that press any more, however late the
        /// look at the computer ends or the engine starts or fails.
        /// </summary>
        /// <param name="slot">The one slot the operator changed, or null for all: after a press in the other slot this one's is still answered.</param>
        private void ForgetNvidiaPress(DenoiseFamily? slot)
        {
            _pageOfferOwed = false;
            _delayOwed = false;
            if (slot is { } one && one != _catalog.Find(NvidiaRuntime.EngineId)?.Family) return;
            _lookOwesAnswer = false;
            _lookAsked++;
        }

        /// <summary>A slot says an engine processes: when it is NVIDIA noise reduction it needs no offer, and its delay is known now.</summary>
        private void SayNvidiaStarted(DenoiseSelectionResult result)
        {
            if (result.EngineId != NvidiaRuntime.EngineId || result.Direction != DenoiseDirection.Receive) return;
            _pageOfferOwed = false;
            if (result.StandIn != null) { _delayOwed = false; SayStandIn(); return; }
            if (_standInSaid is { } other)
            {
                _standInSaid = null;
                if (_catalog.Find(NvidiaRuntime.EngineId) is { } e && StillChosen(e))
                    SayAfter(L("audio.noise_surface.stand_in_ended", ("engine", Lexicon.Get(e.LabelKey)), ("other", NameOf(other))), SpeechSubject.NoiseHelperState);
            }
            SayNvidiaDelay();
        }

        /// <summary>
        /// The card is away and another engine runs in its place: said once for
        /// as long as that lasts, and again when the operator chooses NVIDIA noise
        /// reduction anew. A press's own answer comes first.
        /// </summary>
        private void SayStandIn()
        {
            if (_lookOwesAnswer || _catalog.Find(NvidiaRuntime.EngineId) is not { } e || !StillChosen(e)
                || SlotFor(e)?.StandInEngineId is not { Length: > 0 } other || other == _standInSaid) return;
            _standInSaid = other;
            SayAfter(L("audio.noise_surface.stand_in_started", ("engine", Lexicon.Get(e.LabelKey)), ("other", NameOf(other))), SpeechSubject.NoiseHelperState, VerbosityLevel.Critical);
        }

        /// <summary>
        /// How much it delays the audio, which the press could not say: only this
        /// computer can tell, and only once it runs. Said under the same setting as
        /// the other engines' ("Say delays when choosing an engine") and at the same
        /// verbosity, after whatever is being said, and never written to the log or
        /// the transcript.
        /// </summary>
        private void SayNvidiaDelay()
        {
            if (!_delayOwed || _lookOwesAnswer) return; // the press's own answer comes first
            if (_catalog.Find(NvidiaRuntime.EngineId) is not { } e || !StillChosen(e) || !HasDelay(e.Id, out int? ms) || ms is not int known) return;
            _delayOwed = false;
            if (!Chatty || _config()?.NoiseSayDelays == false) return;
            string name = Lexicon.Get(e.LabelKey) + ". ";
            string words = name + L("audio.noise_surface.delay_clause", ("ms", known));
            JJTrace.WithheldText.Withhold(words, name.Length, name + "(" + EngineTimings.Note + ")");
            SayAfter(words, SpeechSubject.NoiseHelperState, VerbosityLevel.Chatty);
        }

        /// <summary>
        /// The slot says NVIDIA noise reduction could not start or has stopped.
        /// True when that is dealt with here: the true reason is said, or was
        /// already. False leaves the sentence every engine has for a start that
        /// failed, which is all there is to say when it is only that.
        /// </summary>
        private bool SayWhyNvidiaStopped()
        {
            if (_catalog.Find(NvidiaRuntime.EngineId) is not { } e) return false;
            _delayOwed = false;
            if (_lookOwesAnswer) return true;
            // The computer is still being looked at for a truer reason: say it when that has ended.
            long asked = _lookAsked;
            if (e.AfterLook?.Invoke(() => _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (asked == _lookAsked && StillChosen(e) && !SayReason(e)) SayStartFailed();
                })) == true) return true;
            return SayReason(e);
        }

        /// <summary>Say what keeps it from running, or offer the page that mends it. False when there is no more to say than that it failed.</summary>
        private bool SayReason(DenoiseEngineEntry e)
        {
            var reason = SafeAvailability(e);
            if (reason != Unavailability.None && reason == _reasonSaid) return true;
            if (reason is Unavailability.None or Unavailability.InitFailed) return false;
            if (OfferPage(e, replaced: null)) return true;
            _reasonSaid = reason;
            SayAfter(UnavailableSentence(e, reason, kept: true, replaced: null, DenoiseDirection.Receive), SpeechSubject.NoiseHelperState, VerbosityLevel.Critical);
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
        private bool OfferPage(DenoiseEngineEntry e, string? replaced)
        {
            bool owed = _pageOfferOwed;
            _pageOfferOwed = false;
            var reason = SafeAvailability(e);
            if (!owed || _asking || reason is not (Unavailability.RuntimeMissing or Unavailability.RuntimeTooOld or Unavailability.DriverTooOld)) return false;
            if (_radio() is { Transmitting: true }) return false;
            _reasonSaid = reason;
            _asking = true;
            NvidiaPageAnswer answer;
            try
            {
                answer = (PageOffer ?? NvidiaPageOffer.App)(
                    UnavailableSentence(e, reason, kept: true, replaced, DenoiseDirection.Receive),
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
            void SayIt() => Say(text, SpeechSubject.NoiseUnavailable);
            if (AfterWindowSettles is { } later) later(SayIt); else SayIt();
            return true;
        }
    }
}
