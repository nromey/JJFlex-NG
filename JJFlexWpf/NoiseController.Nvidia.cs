using System;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    /// <summary>
    /// The noise controller's part of NVIDIA noise reduction (#768): what a
    /// press says when the engine could not run the last time anybody looked,
    /// the offer to open NVIDIA's page, and the reason said when it stops.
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
        private bool _asking;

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
            _pageOfferOwed = mayOffer && speak && _quiet == 0;
            _lookOwesAnswer = answerWaits;
            look(() =>
            {
                if (!answerWaits) return;
                // On the look's own thread: the rest belongs to the UI's.
                _scheduler.After(TimeSpan.Zero, () =>
                {
                    if (asked != _lookAsked) return;
                    _lookOwesAnswer = false;
                    if (SlotFor(e) is not { Enabled: true } slot || slot.ChosenEngineId != e.Id) return; // turned off again, or replaced
                    if (OfferPage(e, replaced)) return;
                    using var oneUtterance = OneUtterance();
                    SpeakComputerOn(e, replaced);
                });
            });
            return answerWaits;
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
            if (_lookOwesAnswer) return true;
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
