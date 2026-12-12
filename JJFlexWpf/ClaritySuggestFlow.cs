using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using JJPortaudio;
using Radios;
using Radios.Listenback;

namespace JJFlexWpf
{
    /// <summary>
    /// JJ Clarity's "listen to my voice and suggest" pass as an operator flow,
    /// windowless (Sprint 49 Track J phase 2, J7, #736). It reads recordings
    /// the operator has ALREADY made, measures, proposes, renders before and
    /// after, and changes nothing: only the window's Keep, the operator's own
    /// choice, writes a setting (never auto-apply, #262).
    /// </summary>
    /// <remarks>
    /// <para><b>It never keys the radio</b> and never asks for a take to be
    /// made: nothing here reaches a radio, a microphone or the transmit
    /// stream. It reads a take's files and renders through the audition's
    /// offline twin, in instances of the twin's own. (Question 4's default;
    /// a source pin in the tests holds it.)</para>
    /// <para><b>Two recordings, two jobs.</b> The MEASUREMENT is of an off-air
    /// listen-back take: what another ham would hear (#456), the newest take
    /// under the takes folder. The GUARD and the before-and-after are run on
    /// the operator's own microphone audio, the retained Check your audio
    /// take: the audition's take while Check your audio holds one, else the
    /// newest take the operator kept or recorded in the recordings folder.
    /// A microphone recording never stands in for the off-air take (#456,
    /// question 3's standing ruling).</para>
    /// <para><b>The radio's own recorder is not wired.</b> Phase 1 built the
    /// step for it (<c>ClaritySuggest.FromAudio</c>, labelled as the stand-in),
    /// but the app has no road that brings the radio recorder's audio into
    /// memory: it records and plays on the radio. Reported for a ruling.</para>
    /// <para><b>The peak guard judges at the limiter's INPUT</b> (item 6),
    /// rendered through the twin's chain up to the limiter, the compressor
    /// included; with the limiter on, its ceiling is the ceiling the guard
    /// tests against. What is PLAYED is the whole chain, the limiter
    /// included: what would be sent.</para>
    /// </remarks>
    internal sealed class ClaritySuggestFlow
    {
        /// <summary>The folder the pass's two renders are written to for playing: private like the audition's, emptied when the window opens and closes, traced nowhere by path.</summary>
        internal const string FolderName = "ClaritySuggestTakes";

        internal static string DefaultFolder => Path.Combine(RadioConfig.AppDataRoot, FolderName);

        /// <summary>Which of the operator's own recordings the guard and the renders used.</summary>
        internal enum RetainedKind
        {
            /// <summary>None was found: the pass says one is needed.</summary>
            None,
            /// <summary>The audition's take, while Check your audio holds one.</summary>
            AuditionTake,
            /// <summary>The newest microphone take in the recordings folder (a kept audition take, or one recorded there).</summary>
            RecordingsTake,
        }

        /// <summary>The operator's own microphone recording, found on disk.</summary>
        internal sealed record RetainedTake(string Path, RetainedKind Kind);

        /// <summary>Everything the pass reads, as functions, so a test supplies its own and nothing here opens a window, a device or a radio.</summary>
        internal sealed class Sources
        {
            /// <summary>The newest off-air listen-back take's folder, or null.</summary>
            public Func<string?> NewestOffAirTake { get; init; } = () => Dialogs.ListenbackTakes.NewestDirectory(Dialogs.ListenbackTakes.OffAirOnly);

            /// <summary>The operator's own retained microphone take, or null.</summary>
            public Func<RetainedTake?> Retained { get; init; } = () => FindRetained(ChainAuditionFolder.DefaultPath, RecordingStore.FolderPath);

            /// <summary>A take file as mono samples at the transmit rate, or null when it cannot be read. The app's is the audition's own loader.</summary>
            public Func<string, CancellationToken, (float[] Mono, int Rate)?> Load { get; init; } = Dialogs.CheckYourAudioDialog.LoadAuditionTake;

            /// <summary>JJ Clarity as intended now.</summary>
            public Func<TxClaritySetup> Current { get; init; } = TxAudioConditioning.CaptureClarity;

            /// <summary>The offline twin of the configured chain; the app's is the audition's own.</summary>
            public Func<ChainAuditionTwin> Twin { get; init; } = () => ChainAuditionTwin.ForApp(() => null);
        }

        /// <summary>What one run of the pass found. Nothing in it has been applied anywhere.</summary>
        internal sealed class Outcome
        {
            /// <summary>The analysis step's result: the measurement, the proposal, the guard's work, or its refusal.</summary>
            public ClaritySuggestResult Result { get; init; } = null!;
            /// <summary>JJ Clarity as it was when the pass ran.</summary>
            public TxClaritySetup Current { get; init; } = new();
            /// <summary>The off-air take's mode, for the "cannot measure this mode" sentence; empty when unknown.</summary>
            public string TakeMode { get; init; } = "";
            public RetainedKind Retained { get; init; }
            /// <summary>The retained take's file name without its folder or extension, for the sentence that says which was used; empty when none.</summary>
            public string RetainedName { get; init; } = "";
            /// <summary>Why the chain could not be rendered (an engine the setup asks for cannot run, say); null when it was, or when there was no retained take to render.</summary>
            public ChainProcessing? RenderRefusal { get; init; }
            /// <summary>The offer Keep writes, from <c>TryGetGuardedOffer</c> only; null when there is nothing to keep.</summary>
            public ClarityProposal? Offer { get; init; }
            /// <summary>The before and after renders, level-matched and scaled for playing; null when there is no offer.</summary>
            public ChainAudition.MatchedPair? Pair { get; init; }
            public int Rate { get; init; }
            /// <summary>Whether the operator's own take was rendered through the chain's twin (the guard's renders, and before and after when there is an offer).</summary>
            public bool Rendered { get; init; }
            /// <summary>
            /// The live transmit side as it read when the take was rendered, or
            /// null with no radio (repair 1, B2). The renders are at 48 kHz with
            /// the whole chain running: when the live stream runs at another
            /// rate, when the live chain stands aside (CW, the digital modes),
            /// or when there is no live chain at all, the report says so.
            /// </summary>
            public AuditionLiveState? Live { get; init; }
            /// <summary>The measured off-air take's radio as its header names it (nickname, else model, else serial); empty when not recorded.</summary>
            public string TakeRadio { get; init; } = "";
            /// <summary>When the measured off-air take was made, from its header; null when not recorded.</summary>
            public DateTimeOffset? TakeMade { get; init; }
            /// <summary>Whether Keep would also switch JJ Clarity on (it is off now).</summary>
            public bool KeepSwitchesOn => Offer != null && !Current.Enabled;
            public bool CanKeep => Offer != null;
        }

        private readonly Sources _sources;

        internal ClaritySuggestFlow(Sources? sources = null) => _sources = sources ?? new Sources();

        /// <summary>
        /// Find the operator's own retained microphone take: the audition's
        /// take in its working folder (never one of its three renders), else
        /// the newest "take-" file in the recordings folder. Reads names and
        /// dates only.
        /// </summary>
        internal static RetainedTake? FindRetained(string auditionFolder, string recordingsFolder)
        {
            static string? Newest(string folder, string pattern, Func<string, bool> keep)
            {
                try
                {
                    if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
                    return Directory.EnumerateFiles(folder, pattern).Where(keep)
                        .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                }
                catch (Exception) { return null; }
            }
            static bool IsRender(string path)
            {
                string stem = Path.GetFileNameWithoutExtension(path);
                foreach (AuditionRender render in Enum.GetValues(typeof(AuditionRender)))
                    if (stem.EndsWith("-" + render.ToString().ToLowerInvariant(), StringComparison.Ordinal)) return true;
                return false;
            }
            if (Newest(auditionFolder, "audition-*.wav", p => !IsRender(p)) is { } audition) return new RetainedTake(audition, RetainedKind.AuditionTake);
            if (Newest(recordingsFolder, "take-*.wav", _ => true) is { } kept) return new RetainedTake(kept, RetainedKind.RecordingsTake);
            return null;
        }

        /// <summary>
        /// Run the pass: measure the newest off-air take, propose, guard the
        /// proposal against the operator's own audio at the limiter's input,
        /// and render before and after. On a worker: it may take a while, and
        /// gives up with an <see cref="OperationCanceledException"/> once
        /// <paramref name="cancel"/> is set. Changes nothing.
        /// </summary>
        internal Outcome Run(CancellationToken cancel, Action<double>? progress)
        {
            var current = (_sources.Current() ?? new TxClaritySetup()).Clone();
            string? directory = _sources.NewestOffAirTake();
            string mode = "", takeRadio = "";
            DateTimeOffset? takeMade = null;
            if (directory != null)
            {
                try
                {
                    // The newest take may be another radio's or another day's:
                    // its own header says whose and when, and the report says it.
                    var header = TakeReader.Inspect(directory);
                    mode = header.Get("mode") ?? "";
                    takeRadio = FirstSaid(header.Get("nickname"), header.Get("model"), header.Get("serial"));
                    if (DateTimeOffset.TryParse(header.Get("created-utc"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var made)) takeMade = made;
                }
                catch (Exception) { mode = ""; }
            }

            // The operator's own audio, taken as far as the in-process stages once.
            var retained = _sources.Retained();
            ChainAuditionTwin.ClarityRenders? renders = null;
            ChainProcessing? refusal = null;
            float[]? raw = null;
            int rate = 0;
            if (retained != null)
            {
                var loaded = _sources.Load(retained.Path, cancel);
                if (loaded is { } take && take.Mono.Length > 0)
                {
                    raw = take.Mono;
                    rate = take.Rate;
                    renders = _sources.Twin().PrepareClarity(raw, rate, cancel, progress, out refusal);
                }
                else retained = null; // found, and could not be read: the same as none
            }
            cancel.ThrowIfCancellationRequested();

            // The guard renders at the LIMITER'S INPUT, with JJ Clarity on and
            // the settings it is given: settings that add nothing are the
            // stage off, so the baseline is right with the whole stage off too.
            var input = new ClaritySuggestInput(current.ToSettings(),
                RetainedAudio: renders != null ? raw : null,
                RetainedRate: renders != null ? rate : 0,
                LimiterCeilingDbfs: renders?.LimiterCeilingDbfs,
                Render: renders == null ? null : settings => renders.AtLimiterInput(true, settings),
                StageEnabled: current.Enabled)
            {
                // The brightness solve's lift model, at Clarity's own output (2026-11-26).
                SolveRender = renders == null ? null : settings => renders.AtClarityOutput(true, settings),
            };
            var result = ClaritySuggest.FromTake(directory ?? "", input, reuseRender: true);
            cancel.ThrowIfCancellationRequested();

            ClarityProposal? offer = null;
            ChainAudition.MatchedPair? pair = null;
            if (renders != null && result.TryGetGuardedOffer(out var guarded))
            {
                offer = guarded;
                // What would be SENT, before and after, the limiter included,
                // level-matched on speech loudness (#262). Before is the setting
                // in force, its own starting frequency included; after is the
                // guarded offer, at the starting frequency it names (S7): so the
                // pair is what Keep would change, never both at the new one.
                var before = renders.Sent(current.Enabled, current.ToSettings());
                cancel.ThrowIfCancellationRequested();
                var after = renders.Sent(true, guarded.Proposed);
                pair = ChainAudition.MatchPair(before, after, renders.SentLatencySamples, rate);
            }
            System.Diagnostics.Trace.WriteLine(TraceLine(result, retained?.Kind ?? RetainedKind.None, refusal, offer)
                + (renders == null ? "" : LiveTrace(renders.Live)));
            return new Outcome
            {
                Result = result, Current = current, TakeMode = mode, TakeRadio = takeRadio, TakeMade = takeMade,
                Rendered = renders != null, Live = renders?.Live,
                Retained = retained?.Kind ?? RetainedKind.None,
                RetainedName = retained == null ? "" : Path.GetFileNameWithoutExtension(retained.Path),
                RenderRefusal = refusal, Offer = offer, Pair = pair, Rate = rate,
            };
        }

        /// <summary>One trace line for a run: facts only, no path and no words of the operator's.</summary>
        internal static string TraceLine(ClaritySuggestResult r, RetainedKind retained, ChainProcessing? refusal, ClarityProposal? offer) =>
            FormattableString.Invariant($"JJ Clarity suggest pass: {(r.Available ? "measured" : "refused (" + r.Refusal + ")")}, source {r.Source}, retained take {retained}")
            + (refusal != null ? ", chain not rendered (" + refusal.UnavailableKey + ")" : "")
            + (r.Proposal == null ? "" : FormattableString.Invariant(
                $", presence shortfall {r.Proposal.PresenceShortfallDb:F1} dB ({r.Proposal.Brightness}), fullness shortfall {r.Proposal.FullnessShortfallDb:F1} dB ({r.Proposal.Fullness})"))
            + (r.Guard == null ? ", guard not run" : FormattableString.Invariant(
                $", guard at the limiter's input: {r.Guard.Steps} steps, {(r.Guard.Withdrawn ? "withdrawn" : r.Guard.Reduced ? "reduced" : "as proposed")}, over full scale {r.Guard.OverFullScaleBefore} before and {r.Guard.OverFullScaleAfter} after, peak {r.Guard.PeakBeforeDbfs:F1} to {r.Guard.PeakAfterDbfs:F1} dBFS, ceiling {(r.Guard.CeilingDbfs is double c ? c.ToString("F1", CultureInfo.InvariantCulture) : "none")}"))
            + (r.Prediction is not { } e ? "" : FormattableString.Invariant(
                $", predicted lift {e.PredictedLiftDb:F2} dB in {e.RegionLowHz} to {e.RegionHighHz} Hz (solved {e.SolvedLiftDb:F2}, most {e.MostLiftDb:F2}, limit {e.Limit}), tune {e.TuneHz:0} Hz")
                + (e.LoweredFromTuneHz is float from ? FormattableString.Invariant($" lowered from {from:0} Hz (most there {e.MostAtFirstTuneDb ?? 0:F2})") : "")
                + (e.RefusedLowerTuneHz is float refused ? FormattableString.Invariant($", {refused:0} Hz refused by the peak guard (it would have lifted {e.RefusedLowerLiftDb ?? 0:F2}; most at {e.TuneHz:0} Hz {e.MostAtFirstTuneDb ?? 0:F2})") : "")
                + (e.TunesTried.Count > 1 ? ", tunes tried " + string.Join(" ", e.TunesTried.Select(t => t.ToString("0", CultureInfo.InvariantCulture))) : ""))
            + (offer == null ? ", nothing to keep" : ", offer " + offer.Proposed);

        /// <summary>The live side for the trace line: facts only.</summary>
        private static string LiveTrace(AuditionLiveState? live) => live == null
            ? "; rendered at 48 kHz with no live chain"
            : FormattableString.Invariant($"; rendered at 48 kHz, live rate {live.TransmitRateHz} Hz, live mode {live.TransmitMode}")
                + (live.ChainStandsAside ? ", the live chain stands aside" : "");

        private static string FirstSaid(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

        /// <summary>A take's date and time as the report says it: the operator's own long date and short time.</summary>
        internal static string WhenText(DateTimeOffset made) => made.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);

        // ── The report: assembled sentences, every one a DRAFT PROSE key ──

        private static string N(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture);

        private static string Fact(string? value) => string.IsNullOrWhiteSpace(value) ? Lexicon.Get("audio.clarity_suggest.fact_unknown") : value!;

        /// <summary>
        /// What the pass found, as the sentences an operator hears, in order:
        /// which recording it measured, what the radio was doing to it, what
        /// it found and proposes for each band, what the peak guard did, which
        /// of the operator's own recordings it used, what Keep would do, and
        /// that nothing has been changed. A refusal says why and what is
        /// needed. It never says the chain is free of clipping.
        /// </summary>
        internal static IReadOnlyList<string> Report(Outcome o)
        {
            var parts = new List<string>();
            var r = o.Result;
            if (!r.Available)
            {
                parts.Add(r.Refusal switch
                {
                    ClaritySuggestRefusal.NoTake => Lexicon.Get("audio.clarity_suggest.refused.no_take"),
                    ClaritySuggestRefusal.NotPlayable => Lexicon.Get("audio.clarity_suggest.refused.not_playable"),
                    ClaritySuggestRefusal.NoSpeechRender => Lexicon.Get("audio.clarity_suggest.refused.no_speech_render", ("mode", Fact(o.TakeMode))),
                    ClaritySuggestRefusal.PassbandHoldsNoBand => Lexicon.Get("audio.clarity_suggest.refused.passband_holds_no_band"),
                    ClaritySuggestRefusal.NoTransmitFilter => Lexicon.Get("audio.clarity_suggest.refused.no_transmit_filter"),
                    _ => Lexicon.Get("audio.clarity_suggest.refused.too_little_speech"),
                });
                parts.Add(Lexicon.Get("audio.clarity_suggest.changes_nothing"));
                return parts;
            }

            parts.Add(Lexicon.Get(r.Source == ClaritySuggestSource.RadioRecorderStandIn
                ? "audio.clarity_suggest.source_radio_recorder" : "audio.clarity_suggest.source_off_air"));
            // Which take that was: the newest one may be another radio's, or an
            // older day's (repair 1, from Codex's note). Its own header's facts.
            if (r.Source != ClaritySuggestSource.RadioRecorderStandIn && (o.TakeRadio.Length > 0 || o.TakeMade != null || o.TakeMode.Length > 0))
                parts.Add(Lexicon.Get("audio.clarity_suggest.measured_take", ("radio", Fact(o.TakeRadio)), ("mode", Fact(o.TakeMode)),
                    ("when", o.TakeMade is { } made ? WhenText(made) : Fact(null))));
            // What the radio was doing: the measurement is of the whole chain,
            // not of the voice alone (#262's honesty constraint).
            var radio = r.Radio ?? RadioProcessingFacts.Unknown;
            parts.Add(Lexicon.Get("audio.clarity_suggest.radio_was",
                ("processor", Fact(radio.Processor)), ("processor_level", Fact(radio.ProcessorLevel)),
                ("compander", Fact(radio.Compander)), ("compander_level", Fact(radio.CompanderLevel)), ("mic_gain", Fact(radio.MicGain))));

            // Every sentence below is chosen from the FINAL outcome: the offer, else what the guard left of the
            // solved proposal, else (no recording, or the chain not rendered, so nothing was solved or guarded) the
            // rule's proposal, which is then the final one. Never from the rule's first proposal once the solve and
            // the guard have superseded it (repair 3, 2026-12-07, Codex's B3: the closing summary came from it, and
            // said "needs no more" after a useful lower tune the guard had refused).
            var final = o.Offer ?? r.Guard?.Proposal ?? r.Proposal;
            if (final != null)
            {
                parts.Add(BandSentence(high: true, final.Brightness, final.PresenceShortfallDb, final.Proposed.High, r.Prediction));
                // A lower starting frequency than the one first tried is named, so it is heard before it is kept (S7, 2026-12-07).
                if (final.Brightness == ClarityJudgement.Proposed && r.Prediction is { LoweredFromTuneHz: not null } lowered) parts.Add(TuneLoweredSentence(lowered));
                // What the brightness offer is predicted to do, from the operator's own recording (2026-11-26).
                if (final.Brightness == ClarityJudgement.Proposed && r.Prediction is { } expect) parts.Add(ExpectSentence(expect));
                parts.Add(BandSentence(high: false, final.Fullness, final.FullnessShortfallDb, final.Proposed.Low, null));
            }

            if (r.Guard is { } guard)
            {
                if (guard.Withdrawn) parts.Add(Lexicon.Get("audio.clarity_suggest.guard_withdrawn"));
                else if (guard.Reduced) parts.Add(Lexicon.Get("audio.clarity_suggest.guard_reduced", ("steps", guard.Steps.ToString(CultureInfo.InvariantCulture))));
                // Overs that were there before stay there: said, never called fixed.
                if (guard.OverFullScaleBefore > 0)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.already_past_full_scale",
                        ("samples", guard.OverFullScaleBefore.ToString(CultureInfo.InvariantCulture))));
            }
            else if (final is { IsNothing: false })
            {
                // Something is proposed and the guard could not run: nothing can be heard or kept.
                parts.Add(o.RenderRefusal is { } refused && refused.UnavailableKey.Length > 0
                    ? Lexicon.Get("audio.clarity_suggest.cannot_render", ("reason", Lexicon.Get(refused.UnavailableKey, refused.UnavailableArgs.ToArray())))
                    : Lexicon.Get("audio.clarity_suggest.recording_needed"));
            }

            // What the renders are NOT (repair 1, B2): they are the whole chain
            // at 48 kHz. Said whenever the guard judged on them, so with or
            // without an offer: the live rate when it differs (the audition's
            // own sentence), that the live chain stands aside in this mode, or
            // that there is no live chain at all.
            if (o.Rendered && r.Guard != null)
            {
                if (o.Live == null) parts.Add(Lexicon.Get("audio.clarity_suggest.no_live_chain"));
                else
                {
                    if (o.Live is { TransmitRateHz: > 0 and not 48000 } other)
                        parts.Add(Lexicon.Get("audio.audition.verdict.rendered_at_48k", ("rate", N(other.TransmitRateHz / 1000.0))));
                    if (o.Live.ChainStandsAside)
                        parts.Add(Lexicon.Get("audio.clarity_suggest.stands_aside", ("mode", Fact(o.Live.TransmitMode))));
                }
            }

            if (o.CanKeep)
            {
                // Which of the operator's own recordings before and after are made from: said only when there is something to hear.
                if (o.Retained != RetainedKind.None)
                    parts.Add(Lexicon.Get(o.Retained == RetainedKind.AuditionTake
                        ? "audio.clarity_suggest.retained_audition" : "audio.clarity_suggest.retained_recording", ("file", o.RetainedName)));
                if (o.Pair is { LevelMatched: false }) parts.Add(Lexicon.Get("audio.clarity_suggest.not_level_matched"));
                parts.Add(Lexicon.Get(o.KeepSwitchesOn ? "audio.clarity_suggest.can_keep_switches_on" : "audio.clarity_suggest.can_keep"));
            }
            // "Needs no more" only when the final outcome found no band short. A band found short and left as it is
            // (at the rule's most, withdrawn by the guard, unable to lift, a lower tune refused) ends with no summary:
            // its own sentence has already said why nothing is offered.
            else if (NoBandShort(final)) parts.Add(Lexicon.Get("audio.clarity_suggest.nothing_needed"));
            parts.Add(Lexicon.Get("audio.clarity_suggest.changes_nothing"));
            return parts;
        }

        /// <summary>
        /// Whether the final outcome found no band short, the one outcome the
        /// report ends with "needs no more JJ Clarity" (repair 3, 2026-12-07):
        /// each band either has enough already or could not be judged inside
        /// the transmit filter, and at least one was judged. Any band found
        /// short (proposed, at the rule's most, withdrawn by the peak guard,
        /// unable to lift measurably) is not "nothing needed", whether or not
        /// anything could be offered for it.
        /// </summary>
        internal static bool NoBandShort(ClarityProposal? final)
        {
            if (final == null) return false;
            static bool Unshort(ClarityJudgement j) => j is ClarityJudgement.AlreadyEnough or ClarityJudgement.RegionOutsidePassband;
            return Unshort(final.Brightness) && Unshort(final.Fullness)
                && (final.Brightness == ClarityJudgement.AlreadyEnough || final.Fullness == ClarityJudgement.AlreadyEnough);
        }

        /// <summary>One band's sentence: what was found against the reference, and what is proposed for it. Each a whole key.</summary>
        private static string BandSentence(bool high, ClarityJudgement judgement, double shortfallDb, ClarityBand proposed, ClarityLiftPrediction? prediction)
        {
            (string, object?) shortfall = ("shortfall", N(shortfallDb));
            switch (judgement)
            {
                case ClarityJudgement.Proposed:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.proposed" : "audio.clarity_suggest.fullness.proposed", shortfall,
                        ("mix", N(proposed.MixPercent)), ("tune", N(proposed.TuneHz, "0")), ("drive", N(proposed.DriveDb)),
                        ("harmonics", NoiseController.ClarityHarmonicsName(TxClarityHarmonics.ToWord(proposed.Harmonics))));
                case ClarityJudgement.AlreadyEnough:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.already_enough" : "audio.clarity_suggest.fullness.already_enough", shortfall);
                case ClarityJudgement.RegionOutsidePassband:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.outside_passband" : "audio.clarity_suggest.fullness.outside_passband");
                case ClarityJudgement.AtTheRulesMost:
                    // Already at the top from the tune first tried, and a lower one could have lifted it measurably but the
                    // peak guard refused it (repair 3, from Codex's note on recheck 2): the peaks are named, as in B2.
                    if (high && prediction is { RefusedLowerTuneHz: not null } refusedFromMost) return AtMostLowerRefusedSentence(refusedFromMost, shortfallDb);
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.at_most" : "audio.clarity_suggest.fullness.at_most", shortfall);
                case ClarityJudgement.CannotLiftItMeasurably:
                    // A lower starting frequency could lift it measurably, but the peak guard refused it (Codex's B2):
                    // the peaks stopped it, not the voice, so "cannot help" would be untrue. Nothing is offered either way.
                    if (high && prediction is { RefusedLowerTuneHz: not null } refused) return LowerRefusedSentence(refused, shortfallDb);
                    // Lower starting frequencies were tried too (S7): the sentence says how low, and the most any could do (S6).
                    if (high && prediction is { TunesTried.Count: > 1 } tried)
                        return Lexicon.Get("audio.clarity_suggest.brightness.cannot_lift_lower", shortfall,
                            ("most", Decibels(tried.MostLiftDb)), ("lowest", N(tried.TunesTried.Min(), "0")));
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.cannot_lift" : "audio.clarity_suggest.fullness.cannot_lift", shortfall,
                        ("most", Decibels(prediction?.MostLiftDb ?? 0)));
                default:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.withdrawn" : "audio.clarity_suggest.fullness.withdrawn", shortfall);
            }
        }

        /// <summary>
        /// A decibel figure as a sentence takes it: one decimal at most, never
        /// below zero, and its unit, singular for exactly one (#1342's trap).
        /// </summary>
        internal static string Decibels(double db)
        {
            string n = N(Math.Max(0.0, Math.Round(db, 1)));
            bool one = n == "1";
            return n + " " + Lexicon.Get(one ? "audio.unit.decibel" : "audio.unit.decibels");
        }

        /// <summary>
        /// What the brightness offer is predicted to lift the region it measured
        /// short by (2026-11-26), and, when that falls short of the shortfall,
        /// why: the most the band can do within its ranges, or the peak guard.
        /// Each a whole key; the numbers formatted before they reach it.
        /// </summary>
        internal static string ExpectSentence(ClarityLiftPrediction e)
        {
            var args = new (string, object?)[]
            {
                ("lift", Decibels(e.PredictedLiftDb)), ("shortfall", Decibels(e.ShortfallDb)),
                ("most", Decibels(e.MostLiftDb)),
                ("low", N(e.RegionLowHz, "0")), ("high", N(e.RegionHighHz, "0")),
            };
            return Lexicon.Get(e.Limit switch
            {
                ClarityLiftLimit.None => "audio.clarity_suggest.brightness.expect",
                ClarityLiftLimit.PeakGuard => "audio.clarity_suggest.brightness.expect_guard",
                _ => "audio.clarity_suggest.brightness.expect_most",
            }, args);
        }

        /// <summary>
        /// The offer starts brightness lower than the tune first tried (S7,
        /// 2026-12-07): from where to where, and the most the first could lift,
        /// so the operator hears the change named before keeping it. One key;
        /// the numbers formatted before they reach it.
        /// </summary>
        internal static string TuneLoweredSentence(ClarityLiftPrediction e) => Lexicon.Get("audio.clarity_suggest.brightness.tune_lowered",
            ("from", N(e.LoweredFromTuneHz ?? e.TuneHz, "0")), ("to", N(e.TuneHz, "0")), ("most_from", Decibels(e.MostAtFirstTuneDb ?? 0)));

        /// <summary>
        /// Nothing is offered for brightness although a lower starting
        /// frequency could have lifted it measurably: the peak guard refused
        /// that offer (Codex's B2, repaired 2026-12-07). The shortfall, the
        /// tune first tried and the most it could lift, the lower one and what
        /// it would have lifted. One key; the numbers formatted before they
        /// reach it.
        /// </summary>
        internal static string LowerRefusedSentence(ClarityLiftPrediction e, double shortfallDb) => Lexicon.Get("audio.clarity_suggest.brightness.lower_refused_by_guard",
            ("shortfall", N(shortfallDb)), ("from", N(e.TuneHz, "0")), ("most_from", Decibels(e.MostAtFirstTuneDb ?? 0)),
            ("lower", N(e.RefusedLowerTuneHz ?? e.TuneHz, "0")), ("lift", Decibels(e.RefusedLowerLiftDb ?? 0)));

        /// <summary>
        /// Brightness is already at the rule's most from the tune first tried,
        /// and a lower starting frequency could have lifted the region
        /// measurably, but the peak guard refused that offer (repair 3,
        /// 2026-12-07, from Codex's note on recheck 2). The shortfall, the tune
        /// first tried, the lower one and what it would have lifted. Its own
        /// key, not <c>lower_refused_by_guard</c>: that one says the first tune
        /// could lift "too little to hear", which describes a weak tune, not one
        /// already at its top. One key; the numbers formatted before they reach it.
        /// </summary>
        internal static string AtMostLowerRefusedSentence(ClarityLiftPrediction e, double shortfallDb) => Lexicon.Get("audio.clarity_suggest.brightness.at_most_lower_refused_by_guard",
            ("shortfall", N(shortfallDb)), ("from", N(e.TuneHz, "0")),
            ("lower", N(e.RefusedLowerTuneHz ?? e.TuneHz, "0")), ("lift", Decibels(e.RefusedLowerLiftDb ?? 0)));

        // ── The two renders, written for playing ──

        /// <summary>
        /// Write the before and after renders into <paramref name="folder"/>
        /// (made if need be) and return their paths. Mono WAV at the take's
        /// rate, the audition's own writer.
        /// </summary>
        internal static (string Before, string After) WriteRenders(Outcome o, string folder)
        {
            if (o.Pair == null) throw new InvalidOperationException("there is no offer to render");
            Directory.CreateDirectory(folder);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture);
            string before = Path.Combine(folder, "clarity-" + stamp + "-before.wav");
            string after = Path.Combine(folder, "clarity-" + stamp + "-after.wav");
            Write(before, o.Pair.Before, o.Rate);
            Write(after, o.Pair.After, o.Rate);
            return (before, after);
        }

        private static void Write(string path, float[] samples, int rate)
        {
            using var writer = new WavWriter(path, rate, 1);
            writer.Write(samples, samples.Length);
            writer.Finish();
        }
    }
}
