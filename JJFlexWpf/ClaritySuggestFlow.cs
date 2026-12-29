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
            /// <summary>The measured take's transmit filter edges as its header recorded them, hertz; empty when not recorded.</summary>
            public string TakeFilterLow { get; init; } = "";
            public string TakeFilterHigh { get; init; } = "";
            /// <summary>
            /// Whether the compressor ran in the renders the peak guard judged, and its makeup gain there (Sprint 49
            /// words, round four): turning makeup gain down is the one direct way to give the peaks room, so the
            /// report advises it only when the compressor was on with makeup gain to take away.
            /// </summary>
            public bool CompressorOn { get; init; }
            public float? CompressorMakeupDb { get; init; }
            /// <summary>Whether the rendered compressor's makeup gain is above the least it can be set to.</summary>
            public bool CompressorMakeupAboveMinimum => CompressorOn && CompressorMakeupDb is float makeup && makeup > TxCompressorSettings.MinMakeupDb;
            /// <summary>Whether Keep would also switch JJ Clarity on (it is off now).</summary>
            public bool KeepSwitchesOn => Offer != null && !Current.Enabled;
            public bool CanKeep => Offer != null;

            /// <summary>One band as the take was made with it: what its measurement, and "as strong as it can be", are about.</summary>
            internal ClarityBand InTheTake(bool high) => Result.Proposal is not { } p ? default : high ? p.Current.High : p.Current.Low;

            /// <summary>
            /// Whether one band acts today as it did in the take (#1566), to the take's own rounding: whole
            /// hertz, a tenth of a decibel or percent. Two that add nothing are the same whatever is stored.
            /// </summary>
            internal bool SetAsInTheTake(bool high)
            {
                var now = Current.ToSettings();
                ClarityBand take = InTheTake(high), band = high ? now.High : now.Low;
                bool adds = Current.Enabled && !band.AddsNothing;
                if (take.AddsNothing || !adds) return take.AddsNothing && !adds;
                return Math.Abs(take.TuneHz - band.TuneHz) <= 0.5f && Math.Abs(take.DriveDb - band.DriveDb) <= 0.051f
                    && Math.Abs(take.MixPercent - band.MixPercent) <= 0.051f && take.Harmonics == band.Harmonics;
            }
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
            string mode = "", takeRadio = "", filterLow = "", filterHigh = "";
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
                    filterLow = Hertz(header.Get("tx-filter-low"));
                    filterHigh = Hertz(header.Get("tx-filter-high"));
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
                TakeFilterLow = filterLow, TakeFilterHigh = filterHigh,
                CompressorOn = renders?.CompressorOn ?? false, CompressorMakeupDb = renders?.CompressorMakeupDb,
            };
        }

        /// <summary>One trace line for a run: facts only, no path and no words of the operator's.</summary>
        internal static string TraceLine(ClaritySuggestResult r, RetainedKind retained, ChainProcessing? refusal, ClarityProposal? offer) =>
            FormattableString.Invariant($"JJ Clarity suggest pass: {(r.Available ? "measured" : "refused (" + r.Refusal + ")")}, source {r.Source}, retained take {retained}")
            + (refusal != null ? ", chain not rendered (" + refusal.UnavailableForLog + ")" : "")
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

        /// <summary>A header's hertz figure as the details say it, whole; empty when absent or not a number.</summary>
        private static string Hertz(string? value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) && double.IsFinite(hz) ? N(hz, "0") : "";

        private static string FirstSaid(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

        /// <summary>A take's date and time as the report says it: the operator's own long date and short time.</summary>
        internal static string WhenText(DateTimeOffset made) => made.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);

        // ── The report: plain first, then More details (round four, 2026-12-13, #736) ──
        //
        // The main report says what was found and what is suggested in plain words; the figures, the
        // settings and the reasons are in More details. Both are read from the SAME final outcome. Every
        // sentence is a whole lexicon row, worded by Codex (round four) and applied as written.

        private static string N(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture);

        private static string Fact(string? value) => string.IsNullOrWhiteSpace(value) ? Lexicon.Get("audio.clarity_suggest.fact_unknown") : value!;

        /// <summary>
        /// The final outcome every sentence is chosen from: the offer, else what the guard left of the solved
        /// proposal, else (no recording, or the chain not rendered, so nothing was solved or guarded) the
        /// rule's proposal. Never the rule's first proposal once the solve and the guard have superseded it
        /// (repair 3, 2026-12-07, Codex's B3).
        /// </summary>
        private static ClarityProposal? Final(Outcome o) => o.Offer ?? o.Result.Guard?.Proposal ?? o.Result.Proposal;

        /// <summary>
        /// Whether a band's final judgement is a PEAK refusal: nothing is offered because the preview raised
        /// the peaks, not because of the voice. Withdrawn by the guard, or (brightness) a useful lower
        /// starting frequency the guard refused. The compressor advice follows the last of these.
        /// </summary>
        internal static bool PeakRefusal(bool high, ClarityJudgement judgement, ClarityLiftPrediction? prediction) => judgement switch
        {
            ClarityJudgement.Proposed or ClarityJudgement.AlreadyEnough or ClarityJudgement.RegionOutsidePassband
                or ClarityJudgement.AlreadySetSinceTheTake => false,
            ClarityJudgement.AtTheRulesMost or ClarityJudgement.CannotLiftItMeasurably => high && prediction is { RefusedLowerTuneHz: not null },
            _ => true,
        };

        /// <summary>
        /// What the pass found, as the sentences an operator hears, in order (round four's main report): which
        /// recording it checked and whose, that the radio's settings are in it, each band's finding and what
        /// is suggested, what the peak check did, what the preview used, what can be done next, and that
        /// nothing has been changed. A refusal says why and what is needed. The figures are in
        /// <see cref="Details"/>.
        /// </summary>
        /// <param name="playable">False when the preview files could not be written: the report then never
        /// directs the operator to Hear Before or Hear After (round four's no-playback rows), nor says the
        /// suggestion can be heard. The sentences that send the operator to the previews are also gated on
        /// <see cref="Outcome.CanKeep"/>, so a caller passing the default with no offer is not sent to them.</param>
        internal static IReadOnlyList<string> Report(Outcome o, bool playable = true)
        {
            var parts = new List<string>();
            var r = o.Result;
            if (!r.Available)
            {
                parts.Add(r.Refusal switch
                {
                    ClaritySuggestRefusal.NoTake => Lexicon.Get("audio.clarity_suggest.refused.no_take"),
                    ClaritySuggestRefusal.NoClaritySettings => Lexicon.Get("audio.clarity_suggest.refused.no_clarity_settings"),
                    ClaritySuggestRefusal.NotPlayable => Lexicon.Get("audio.clarity_suggest.refused.not_playable"),
                    ClaritySuggestRefusal.NoSpeechRender => Lexicon.Get("audio.clarity_suggest.refused.no_speech_render"),
                    ClaritySuggestRefusal.PassbandHoldsNoBand => Lexicon.Get("audio.clarity_suggest.refused.passband_holds_no_band"),
                    ClaritySuggestRefusal.NoTransmitFilter => Lexicon.Get("audio.clarity_suggest.refused.no_transmit_filter"),
                    _ => Lexicon.Get("audio.clarity_suggest.refused.too_little_speech"),
                });
                if (r.Refusal == ClaritySuggestRefusal.PassbandHoldsNoBand)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.filter_new_take"));
                parts.Add(Lexicon.Get("audio.clarity_suggest.changes_nothing"));
                return parts;
            }

            parts.Add(Lexicon.Get(r.Source == ClaritySuggestSource.RadioRecorderStandIn
                ? "audio.clarity_suggest.source_radio_recorder" : "audio.clarity_suggest.source_off_air"));
            // Which take that was: the newest one may be another radio's, or an older day's (repair 1,
            // from Codex's note). Its own header's facts; they stay in the main report (round four).
            if (r.Source != ClaritySuggestSource.RadioRecorderStandIn && (o.TakeRadio.Length > 0 || o.TakeMade != null || o.TakeMode.Length > 0))
                parts.Add(Lexicon.Get("audio.clarity_suggest.measured_take", ("radio", Fact(o.TakeRadio)), ("mode", Fact(o.TakeMode)),
                    ("when", o.TakeMade is { } made ? WhenText(made) : Fact(null))));
            // The measurement is of the whole chain, not of the voice alone (#262's honesty constraint);
            // the radio's own settings are in More details.
            parts.Add(Lexicon.Get("audio.clarity_suggest.radio_was"));
            // What was measured is not what is set now, so nothing below is about today's sound (#1566).
            if (!o.SetAsInTheTake(high: true) || !o.SetAsInTheTake(high: false))
                parts.Add(Lexicon.Get("audio.clarity_suggest.take_set_differently"));

            var final = Final(o);
            // Checked: the proposal was rendered through the chain and judged by the peak guard. Without
            // that, a proposal is the off-air measurement's alone, and nothing may read as keepable.
            bool guarded = r.Guard != null;
            bool peaks = false;
            if (final != null)
            {
                int lastPeak = -1;
                // The equaliser alternatives are for a band JJ Clarity could not usefully change, never after
                // a peak refusal: the computer's equaliser acts before the peak stages, so a boost can raise the
                // peaks the report has just called too high. The bands are judged independently, so one band's
                // peak refusal withholds BOTH alternatives (Codex's 2026-12-15 words: the peak refusal stands
                // alone; its check of the S1 round reproduced brightness withdrawn beside fullness at its most).
                bool highPeak = PeakRefusal(true, final.Brightness, r.Prediction);
                bool lowPeak = PeakRefusal(false, final.Fullness, null);
                bool eqAlternatives = !highPeak && !lowPeak;
                parts.Add(MainBand(o, high: true, final.Brightness, final.Proposed.High, r.Prediction, guarded));
                if (highPeak) lastPeak = parts.Count - 1;
                else if (eqAlternatives && final.Brightness is ClarityJudgement.AtTheRulesMost or ClarityJudgement.CannotLiftItMeasurably)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.brightness.eq_alternative"));
                if (final.Brightness == ClarityJudgement.Proposed && guarded)
                {
                    // A lower starting frequency is announced, its value in More details (S7; round four).
                    if (r.Prediction is { LoweredFromTuneHz: not null })
                        parts.Add(Lexicon.Get(o.CanKeep && playable ? "audio.clarity_suggest.brightness.tune_lowered" : "audio.clarity_suggest.brightness.tune_lowered_without_playback"));
                    if (r.Prediction is { } expect) parts.Add(ExpectSentence(expect));
                }
                // "The most" was looked for at one starting frequency only (#1566).
                if (r.LowerTunesNotTried && final.Brightness is ClarityJudgement.Proposed or ClarityJudgement.AlreadySetSinceTheTake
                    or ClarityJudgement.AtTheRulesMost or ClarityJudgement.CannotLiftItMeasurably)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.brightness.lower_not_tried"));
                parts.Add(MainBand(o, high: false, final.Fullness, final.Proposed.Low, null, guarded));
                if (lowPeak) lastPeak = parts.Count - 1;
                else if (eqAlternatives && final.Fullness == ClarityJudgement.AtTheRulesMost)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.fullness.eq_alternative"));
                if (final.Brightness == ClarityJudgement.RegionOutsidePassband || final.Fullness == ClarityJudgement.RegionOutsidePassband)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.filter_new_take"));
                // Turning the compressor's makeup gain down is the one direct way to give the peaks room,
                // so it is said only when the preview ran the compressor with makeup gain to take away;
                // once, after the last peak refusal (round four; S2).
                if (lastPeak >= 0)
                {
                    peaks = true;
                    if (o.CompressorOn && o.CompressorMakeupAboveMinimum)
                        parts.Insert(lastPeak + 1, Lexicon.Get("audio.clarity_suggest.peak_retry_compressor"));
                }
            }

            if (r.Guard is { } guard)
            {
                // The withdrawal is said by the band refusals when they account for it (round four).
                if (guard.Withdrawn) { if (!peaks) parts.Add(Lexicon.Get("audio.clarity_suggest.guard_withdrawn")); }
                else if (guard.Reduced) parts.Add(Lexicon.Get("audio.clarity_suggest.guard_reduced"));
                // Overs that were there before stay there: said, never called fixed.
                if (guard.OverFullScaleBefore > 0) parts.Add(Lexicon.Get("audio.clarity_suggest.already_past_full_scale"));
            }
            else if (final is { IsNothing: false })
            {
                // Something is proposed and the guard could not run: nothing can be heard or kept.
                parts.Add(Lexicon.Get(o.RenderRefusal is { UnavailableKey.Length: > 0 }
                    ? "audio.clarity_suggest.cannot_render" : "audio.clarity_suggest.recording_needed"));
            }

            // What the preview is NOT (repair 1, B2): the whole chain at 48 kHz. Said whenever the guard
            // judged on it, with or without an offer.
            if (o.Rendered && r.Guard != null)
            {
                if (o.Live == null) parts.Add(Lexicon.Get("audio.clarity_suggest.no_live_chain"));
                else
                {
                    if (OtherLiveRate(o) != null) parts.Add(Lexicon.Get("audio.clarity_suggest.other_live_rate"));
                    // The mode fact always; the sentence that says the suggestion can be heard only when it can be:
                    // an offer, and its preview files saved (the words repair, 2026-12-15, Codex's blocker 2). With
                    // nothing to hear, the mode fact alone, in the audition's existing row.
                    if (o.Live.ChainStandsAside)
                        parts.Add(o.CanKeep && playable
                            ? Lexicon.Get("audio.clarity_suggest.stands_aside", ("mode", Fact(o.Live.TransmitMode)))
                            : Lexicon.Get("audio.audition.verdict.mode_stands_aside", ("mode", Fact(o.Live.TransmitMode))));
                }
            }

            if (o.CanKeep)
            {
                if (playable)
                {
                    // Which recording before and after are made from: said only when there is something to hear.
                    if (o.Retained != RetainedKind.None)
                        parts.Add(Lexicon.Get(o.Retained == RetainedKind.AuditionTake
                            ? "audio.clarity_suggest.retained_audition" : "audio.clarity_suggest.retained_recording"));
                    if (o.Pair is { LevelMatched: false }) parts.Add(Lexicon.Get("audio.clarity_suggest.not_level_matched"));
                    parts.Add(Lexicon.Get(o.KeepSwitchesOn ? "audio.clarity_suggest.can_keep_switches_on" : "audio.clarity_suggest.can_keep"));
                }
                else parts.Add(Lexicon.Get(o.KeepSwitchesOn ? "audio.clarity_suggest.can_keep_switches_on_without_playback" : "audio.clarity_suggest.can_keep_without_playback"));
                // Keep switches JJ Clarity on and leaves off a band it suggests nothing for (ruled 2026-12-28),
                // so a band the operator had stored as on is switched off, and that is said.
                var stored = o.Current.ToSettings();
                if (o.KeepSwitchesOn && !o.Offer!.ProposesBrightness && !stored.High.AddsNothing)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.brightness.stays_off_with_keep"));
                if (o.KeepSwitchesOn && !o.Offer!.ProposesFullness && !stored.Low.AddsNothing)
                    parts.Add(Lexicon.Get("audio.clarity_suggest.fullness.stays_off_with_keep"));
            }
            // "Suggests keeping your settings" only when the final outcome found no band short (repair 3), and
            // never with JJ Clarity off, when none of them is in use (#1566): the bands' own sentences say it.
            else if (o.Current.Enabled && NoBandShort(final)) parts.Add(Lexicon.Get("audio.clarity_suggest.nothing_needed"));
            // Turned up since the take: only a new one says whether it is enough.
            else if (final is { Brightness: ClarityJudgement.AlreadySetSinceTheTake } or { Fullness: ClarityJudgement.AlreadySetSinceTheTake })
                parts.Add(Lexicon.Get("audio.clarity_suggest.next_step"));
            parts.Add(Lexicon.Get("audio.clarity_suggest.changes_nothing"));
            return parts;
        }

        /// <summary>The live transmit rate, in kilohertz, when it is not the preview's 48; null otherwise.</summary>
        private static string? OtherLiveRate(Outcome o) =>
            o.Live is { TransmitRateHz: > 0 and not 48000 } other ? N(other.TransmitRateHz / 1000.0) : null;

        /// <summary>
        /// Whether the final outcome found no band short, the one outcome the report closes with "suggests
        /// keeping your settings" (repair 3, 2026-12-07): each band either has enough already or could not be
        /// judged inside the transmit filter, and at least one was judged. Any band found short (proposed, at
        /// the rule's most, withdrawn by the peak guard, unable to lift measurably) is not that, whether or
        /// not anything could be offered for it.
        /// </summary>
        internal static bool NoBandShort(ClarityProposal? final)
        {
            if (final == null) return false;
            static bool Unshort(ClarityJudgement j) => j is ClarityJudgement.AlreadyEnough or ClarityJudgement.RegionOutsidePassband;
            return Unshort(final.Brightness) && Unshort(final.Fullness)
                && (final.Brightness == ClarityJudgement.AlreadyEnough || final.Fullness == ClarityJudgement.AlreadyEnough);
        }

        /// <summary>One band's main sentence: what was found, and what is suggested for it. Each a whole key.</summary>
        private static string MainBand(Outcome o, bool high, ClarityJudgement judgement, ClarityBand proposed, ClarityLiftPrediction? prediction, bool guarded)
        {
            switch (judgement)
            {
                case ClarityJudgement.Proposed:
                    // Unchecked: the rule proposed it, and no preview judged it (no recording, or the chain not rendered).
                    if (!guarded) return Lexicon.Get(high ? "audio.clarity_suggest.brightness.unchecked" : "audio.clarity_suggest.fullness.unchecked");
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.proposed" : "audio.clarity_suggest.fullness.proposed", ("mix", N(proposed.MixPercent)));
                case ClarityJudgement.AlreadyEnough when !o.Current.Enabled:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.already_enough_off" : "audio.clarity_suggest.fullness.already_enough_off");
                case ClarityJudgement.AlreadySetSinceTheTake:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.already_set" : "audio.clarity_suggest.fullness.already_set");
                case ClarityJudgement.AlreadyEnough:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.already_enough" : "audio.clarity_suggest.fullness.already_enough");
                case ClarityJudgement.RegionOutsidePassband:
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.outside_passband" : "audio.clarity_suggest.fullness.outside_passband");
                case ClarityJudgement.AtTheRulesMost:
                    // The setting at its limit is the take's. Changed since, it is not "your current setting" (#1566).
                    if (!o.SetAsInTheTake(high))
                        return high && prediction is { RefusedLowerTuneHz: not null } other ? LowerRefusedSentence(other, other.ShortfallDb)
                            : Lexicon.Get(high ? "audio.clarity_suggest.brightness.at_most_in_take" : "audio.clarity_suggest.fullness.at_most_in_take");
                    // Already at the top from the tune first tried, and the peak guard refused a lower one that could have lifted it (repair 3).
                    if (high && prediction is { RefusedLowerTuneHz: not null } refusedFromMost) return AtMostLowerRefusedSentence(refusedFromMost, refusedFromMost.ShortfallDb);
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.at_most" : "audio.clarity_suggest.fullness.at_most");
                case ClarityJudgement.CannotLiftItMeasurably when high:
                    // The peaks, not the voice, stopped a lower starting frequency that could have lifted it (Codex's B2).
                    if (prediction is { RefusedLowerTuneHz: not null } refused) return LowerRefusedSentence(refused, refused.ShortfallDb);
                    // Lower starting frequencies were tried too (S7).
                    if (prediction is { TunesTried.Count: > 1 }) return Lexicon.Get("audio.clarity_suggest.brightness.cannot_lift_lower");
                    return Lexicon.Get("audio.clarity_suggest.brightness.cannot_lift");
                default:
                    // Withdrawn by the peak guard. (Fullness is never judged unable to lift: the rule never
                    // solves it from a recording, so its retired row has no branch; round four, item 6.)
                    return Lexicon.Get(high ? "audio.clarity_suggest.brightness.withdrawn" : "audio.clarity_suggest.fullness.withdrawn");
            }
        }

        /// <summary>
        /// A decibel figure as a sentence takes it: one decimal at most, never below zero, and its unit,
        /// singular for exactly one (#1342's trap).
        /// </summary>
        internal static string Decibels(double db)
        {
            string n = N(Math.Max(0.0, Math.Round(db, 1)));
            bool one = n == "1";
            return n + " " + Lexicon.Get(one ? "audio.unit.decibel" : "audio.unit.decibels");
        }

        /// <summary>
        /// A SIGNED decibel figure, for the gaps in More details (round four): a gap can be below zero (that
        /// part of the voice is above the reference). "minus 1 decibel", "6 decibels", never minus zero, and
        /// the unit singular when the rounded size is one.
        /// </summary>
        internal static string SignedDecibels(double db)
        {
            bool one = Math.Abs(Math.Round(db, 1)) == 1;
            return Signed(db) + " " + Lexicon.Get(one ? "audio.unit.decibel" : "audio.unit.decibels");
        }

        /// <summary>
        /// A signed figure as a sentence says it: one decimal at most, a negative one with the lexicon's own word
        /// for its sign ("minus 1.2"), and never minus zero.
        /// </summary>
        internal static string Signed(double value)
        {
            double rounded = Math.Round(value, 1);
            if (rounded == 0 || !double.IsFinite(rounded)) return N(double.IsFinite(rounded) ? 0 : rounded);
            return rounded < 0 ? Lexicon.Get("audio.field.minus") + " " + N(-rounded) : N(rounded);
        }

        /// <summary>
        /// What the brightness offer is predicted to do on the operator's own recording (2026-11-26), as the
        /// main report says it: enough to close the gap, the most at this starting frequency, or held back
        /// for the peaks. One whole key each; the figures are in More details.
        /// </summary>
        internal static string ExpectSentence(ClarityLiftPrediction e) => Lexicon.Get(ExpectKey(e, details: false));

        // Whole keys, never built: the lexicon coverage check reads literals only.
        private static string ExpectKey(ClarityLiftPrediction e, bool details) => e.Limit switch
        {
            ClarityLiftLimit.None => details ? "audio.clarity_suggest.details.brightness.expect" : "audio.clarity_suggest.brightness.expect",
            ClarityLiftLimit.PeakGuard => details ? "audio.clarity_suggest.details.brightness.expect_guard" : "audio.clarity_suggest.brightness.expect_guard",
            _ => details ? "audio.clarity_suggest.details.brightness.expect_most" : "audio.clarity_suggest.brightness.expect_most",
        };

        /// <summary>The offer starts brightness lower than the tune first tried (S7): the main sentence. Its frequencies are in More details.</summary>
        internal static string TuneLoweredSentence(ClarityLiftPrediction e) => Lexicon.Get("audio.clarity_suggest.brightness.tune_lowered");

        /// <summary>Nothing is offered for brightness although a lower starting frequency could have lifted it: the peak guard refused it (Codex's B2). The main sentence.</summary>
        internal static string LowerRefusedSentence(ClarityLiftPrediction e, double shortfallDb) => Lexicon.Get("audio.clarity_suggest.brightness.lower_refused_by_guard");

        /// <summary>Brightness is already at the rule's most from the tune first tried, and the peak guard refused a lower one (repair 3). The main sentence.</summary>
        internal static string AtMostLowerRefusedSentence(ClarityLiftPrediction e, double shortfallDb) => Lexicon.Get("audio.clarity_suggest.brightness.at_most_lower_refused_by_guard");

        // ── More details ──

        /// <summary>
        /// The text behind More details (round four): the radio's settings during the take, the reference,
        /// each band's gap and what was found or suggested with its figures, the peak check's figures, the
        /// preview's context and which recording it used. From the same final outcome as the main report.
        /// A null outcome is a pass that failed: its detail is that it ended before a result.
        /// </summary>
        internal static IReadOnlyList<string> Details(Outcome? o, bool playable = true)
        {
            var d = new List<string>();
            if (o == null) { d.Add(Lexicon.Get("audio.clarity_suggest.details.failed")); return d; }
            var r = o.Result;
            if (!r.Available)
            {
                d.Add(r.Refusal switch
                {
                    ClaritySuggestRefusal.NoTake => Lexicon.Get("audio.clarity_suggest.details.refused.no_take"),
                    ClaritySuggestRefusal.NotPlayable => Lexicon.Get("audio.clarity_suggest.details.refused.not_playable"),
                    ClaritySuggestRefusal.NoClaritySettings => Lexicon.Get("audio.clarity_suggest.refused.no_clarity_settings"),
                    ClaritySuggestRefusal.NoSpeechRender => Lexicon.Get("audio.clarity_suggest.details.refused.no_speech_render", ("mode", Fact(o.TakeMode))),
                    ClaritySuggestRefusal.PassbandHoldsNoBand => Lexicon.Get("audio.clarity_suggest.details.refused.passband_holds_no_band"),
                    ClaritySuggestRefusal.NoTransmitFilter => Lexicon.Get("audio.clarity_suggest.details.refused.no_transmit_filter"),
                    _ => Lexicon.Get("audio.clarity_suggest.details.refused.too_little_speech"),
                });
                if (r.Refusal == ClaritySuggestRefusal.PassbandHoldsNoBand && FilterEdges(o) is { } narrow) d.Add(narrow);
                return d;
            }

            var radio = r.Radio ?? RadioProcessingFacts.Unknown;
            d.Add(Lexicon.Get("audio.clarity_suggest.details.radio_was",
                ("processor", OnOff(radio.Processor)), ("processor_level", Fact(radio.ProcessorLevel)),
                ("compander", OnOff(radio.Compander)), ("compander_level", Fact(radio.CompanderLevel)), ("mic_gain", Fact(radio.MicGain))));

            var final = Final(o);
            bool guarded = r.Guard != null;
            bool peaks = false;
            if (final != null)
            {
                bool Gap(double gap, ClarityJudgement j) => double.IsFinite(gap) && j != ClarityJudgement.RegionOutsidePassband;
                // The reference, once, when there is a measured gap to read against it.
                if (Gap(final.PresenceShortfallDb, final.Brightness) || Gap(final.FullnessShortfallDb, final.Fullness))
                    d.Add(Lexicon.Get("audio.clarity_suggest.details.gap_reference"));
                BandDetails(d, o, high: true, final, guarded, playable);
                BandDetails(d, o, high: false, final, guarded, playable);
                if ((final.Brightness == ClarityJudgement.RegionOutsidePassband || final.Fullness == ClarityJudgement.RegionOutsidePassband)
                    && FilterEdges(o) is { } edges) d.Add(edges);
                peaks = PeakRefusal(true, final.Brightness, r.Prediction) || PeakRefusal(false, final.Fullness, null);
            }

            if (r.Guard is { } g)
            {
                string steps = g.Steps.ToString(CultureInfo.InvariantCulture);
                if (g.Withdrawn) d.Add(Lexicon.Get("audio.clarity_suggest.details.guard_withdrawn", ("steps", steps)));
                else if (g.Reduced) d.Add(Lexicon.Get("audio.clarity_suggest.details.guard_reduced", ("steps", steps)));
                // The peak figures, for a peak refusal, a reduction or overs that were there before.
                if (peaks || g.Reduced || g.Withdrawn || g.OverFullScaleBefore > 0)
                {
                    d.Add(Lexicon.Get("audio.clarity_suggest.details.peak_comparison", ("before", Signed(g.PeakBeforeDbfs)), ("after", Signed(g.PeakAfterDbfs))));
                    d.Add(g.CeilingDbfs is double ceiling
                        ? Lexicon.Get("audio.clarity_suggest.details.peak_ceiling", ("ceiling", Signed(ceiling)))
                        : Lexicon.Get("audio.clarity_suggest.details.peak_ceiling_off"));
                }
                if (g.OverFullScaleBefore > 0)
                    d.Add(Lexicon.Get("audio.clarity_suggest.details.already_past_full_scale",
                        ("before", g.OverFullScaleBefore.ToString(CultureInfo.InvariantCulture)), ("after", g.OverFullScaleAfter.ToString(CultureInfo.InvariantCulture))));
            }
            else if (final is { IsNothing: false })
            {
                d.Add(o.RenderRefusal is { UnavailableKey.Length: > 0 } refused ? CannotRenderDetail(refused) : Lexicon.Get("audio.clarity_suggest.details.recording_needed"));
            }

            if (o.Rendered && r.Guard != null)
            {
                if (o.Live == null) d.Add(Lexicon.Get("audio.clarity_suggest.details.no_live_chain"));
                else
                {
                    if (OtherLiveRate(o) is { } rate) d.Add(Lexicon.Get("audio.clarity_suggest.details.other_live_rate", ("rate", rate)));
                    // What a kept setting does in this mode, only when there is something to keep (the words
                    // repair, Codex's blocker 2); otherwise the mode fact alone, as the main report says it.
                    if (o.Live.ChainStandsAside)
                        d.Add(o.CanKeep
                            ? Lexicon.Get("audio.clarity_suggest.details.stands_aside", ("mode", Fact(o.Live.TransmitMode)))
                            : Lexicon.Get("audio.audition.verdict.mode_stands_aside", ("mode", Fact(o.Live.TransmitMode))));
                }
            }

            if (o.CanKeep)
            {
                if (o.Retained != RetainedKind.None)
                    d.Add(Lexicon.Get(o.Retained == RetainedKind.AuditionTake
                        ? "audio.clarity_suggest.details.retained_audition" : "audio.clarity_suggest.details.retained_recording", ("file", o.RetainedName)));
                if (playable && o.Pair is { LevelMatched: false }) d.Add(Lexicon.Get("audio.clarity_suggest.details.not_level_matched"));
            }
            else if (o.Current.Enabled && NoBandShort(final)) d.Add(Lexicon.Get("audio.clarity_suggest.details.nothing_needed"));
            return d;
        }

        /// <summary>One band's lines in More details: its gap, then what was found or suggested, with the figures.</summary>
        private static void BandDetails(List<string> d, Outcome o, bool high, ClarityProposal final, bool guarded, bool playable)
        {
            var r = o.Result;
            var judgement = high ? final.Brightness : final.Fullness;
            double gap = high ? final.PresenceShortfallDb : final.FullnessShortfallDb;
            var band = high ? final.Proposed.High : final.Proposed.Low;
            var p = high ? r.Prediction : null;
            // Whole keys, the brightness row then the fullness row: the lexicon coverage check reads literals only.
            string Pick(string brightness, string fullness) => high ? brightness : fullness;
            (string, object?)[] Settings() => SettingsOf(band);
            static (string, object?)[] SettingsOf(ClarityBand band) => new (string, object?)[]
            {
                ("mix", N(band.MixPercent)), ("tune", N(band.TuneHz, "0")), ("drive", Decibels(band.DriveDb)), ("harmonics", HarmonicsDetail(band.Harmonics)),
            };

            if (judgement != ClarityJudgement.RegionOutsidePassband && double.IsFinite(gap))
                d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.gap", "audio.clarity_suggest.details.fullness.gap"), ("gap", SignedDecibels(gap))));
            switch (judgement)
            {
                case ClarityJudgement.Proposed:
                    if (!guarded) { d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.unchecked", "audio.clarity_suggest.details.fullness.unchecked"), Settings())); return; }
                    d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.proposed", "audio.clarity_suggest.details.fullness.proposed"), Settings()));
                    if (high)
                    {
                        if (p is { LoweredFromTuneHz: float from } lowered)
                            d.Add(Lexicon.Get(o.CanKeep && playable ? "audio.clarity_suggest.details.brightness.tune_lowered" : "audio.clarity_suggest.details.brightness.tune_lowered_without_playback",
                                ("from", N(from, "0")), ("most_from", Decibels(lowered.MostAtFirstTuneDb ?? 0)), ("to", N(lowered.TuneHz, "0"))));
                        if (p is { } e)
                        {
                            d.Add(Lexicon.Get(ExpectKey(e, details: true), ("low", N(e.RegionLowHz, "0")), ("high", N(e.RegionHighHz, "0")),
                                ("lift", Decibels(e.PredictedLiftDb)), ("solved", Decibels(e.SolvedLiftDb)), ("most", Decibels(e.MostLiftDb))));
                            d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.prediction_scope"));
                        }
                        else d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.no_prediction"));
                    }
                    // The fullness note invites comparing Hear Before and Hear After: only with a keepable, playable offer.
                    else if (o.CanKeep && playable) d.Add(Lexicon.Get("audio.clarity_suggest.details.fullness.prediction_scope"));
                    return;
                case ClarityJudgement.AlreadyEnough when !o.Current.Enabled:
                    // The gap says it. "Keeping the current setting preserves the balance in your take" is not true of one that is off.
                    return;
                case ClarityJudgement.AlreadySetSinceTheTake:
                    if (high) d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.at_most_settings", Settings()));
                    return;
                case ClarityJudgement.AlreadyEnough:
                    d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.already_enough", "audio.clarity_suggest.details.fullness.already_enough")));
                    return;
                case ClarityJudgement.RegionOutsidePassband:
                    d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.outside_passband", "audio.clarity_suggest.details.fullness.outside_passband")));
                    return;
                case ClarityJudgement.AtTheRulesMost when !o.SetAsInTheTake(high):
                    // The take's figures, never today's as "your current" ones (#1566).
                    if (high && p is { RefusedLowerTuneHz: float lowerThanTakes } t)
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.lower_refused_by_guard", ("from", N(t.TuneHz, "0")), ("most_from", Decibels(t.MostAtFirstTuneDb ?? 0)),
                            ("lower", N(lowerThanTakes, "0")), ("lift", Decibels(t.RefusedLowerLiftDb ?? 0))));
                    else if (high) d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.at_most_settings", SettingsOf(o.InTheTake(high))));
                    return;
                case ClarityJudgement.AtTheRulesMost:
                    if (high && p is { RefusedLowerTuneHz: float lowerFromMost } q)
                    {
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.at_most_lower_refused_by_guard", ("from", N(q.TuneHz, "0")), ("lower", N(lowerFromMost, "0")),
                            ("lift", Decibels(q.RefusedLowerLiftDb ?? 0))));
                        return;
                    }
                    if (high)
                    {
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.at_most"));
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.at_most_settings", Settings()));
                    }
                    else d.Add(Lexicon.Get("audio.clarity_suggest.details.fullness.at_most", ("mix", N(band.MixPercent))));
                    return;
                case ClarityJudgement.CannotLiftItMeasurably when high:
                    if (p is { RefusedLowerTuneHz: float lower } refused)
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.lower_refused_by_guard", ("from", N(refused.TuneHz, "0")), ("most_from", Decibels(refused.MostAtFirstTuneDb ?? 0)),
                            ("lower", N(lower, "0")), ("lift", Decibels(refused.RefusedLowerLiftDb ?? 0))));
                    else if (p is { TunesTried.Count: > 1 } tried)
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.cannot_lift_lower", ("lowest", N(tried.TunesTried.Min(), "0")), ("most", Decibels(tried.MostLiftDb))));
                    else
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.cannot_lift", ("tune", N(p?.TuneHz ?? band.TuneHz, "0")), ("most", Decibels(p?.MostLiftDb ?? 0))));
                    return;
                default:
                    d.Add(Lexicon.Get(Pick("audio.clarity_suggest.details.brightness.withdrawn", "audio.clarity_suggest.details.fullness.withdrawn")));
                    // The estimate before the peak check, only when there was a real one (round four).
                    if (high && p is { SolvedLiftDb: > 0 } before)
                        d.Add(Lexicon.Get("audio.clarity_suggest.details.brightness.withdrawn_prediction", ("solved", Decibels(before.SolvedLiftDb)),
                            ("low", N(before.RegionLowHz, "0")), ("high", N(before.RegionHighHz, "0"))));
                    return;
            }
        }

        /// <summary>A band's harmonics as More details says them: its own rows, not the shared value words.</summary>
        private static string HarmonicsDetail(ClarityHarmonics harmonics) => Lexicon.Get(harmonics switch
        {
            ClarityHarmonics.Odd => "audio.clarity_suggest.details.harmonics.odd",
            ClarityHarmonics.Both => "audio.clarity_suggest.details.harmonics.both",
            _ => "audio.clarity_suggest.details.harmonics.even",
        });

        /// <summary>A take header's processor or compander switch ("True", "False") as on or off; anything else as recorded, or unavailable.</summary>
        private static string OnOff(string? value) =>
            bool.TryParse(value, out bool on) ? Lexicon.Get(on ? "audio.noise_surface.state.on" : "audio.noise_surface.state.off") : Fact(value);

        /// <summary>The measured take's transmit filter, when its header recorded both edges.</summary>
        private static string? FilterEdges(Outcome o) =>
            o.TakeFilterLow.Length > 0 && o.TakeFilterHigh.Length > 0
                ? Lexicon.Get("audio.clarity_suggest.details.filter_edges", ("low", o.TakeFilterLow), ("high", o.TakeFilterHigh))
                : null;

        /// <summary>Why the preview could not be made, as More details says it: the twin's refusal mapped to this window's own rows (the audition's own mention routes this window has not).</summary>
        private static string CannotRenderDetail(ChainProcessing refused)
        {
            string? engine = refused.UnavailableArgs.FirstOrDefault(a => a.Name == "engine").Value?.ToString();
            (string, object?) named = ("engine", string.IsNullOrWhiteSpace(engine) ? Fact(null) : engine);
            return refused.UnavailableKey switch
            {
                ChainAuditionTwin.WrongRateKey => Lexicon.Get("audio.clarity_suggest.details.cannot_render.wrong_rate"),
                ChainAuditionTwin.EngineUnavailableKey => Lexicon.Get("audio.clarity_suggest.details.cannot_render.engine_unavailable", named),
                ChainAuditionTwin.EngineNotReadyKey => Lexicon.Get("audio.clarity_suggest.details.cannot_render.engine_not_ready", named),
                ChainAuditionTwin.EngineFailedKey => Lexicon.Get("audio.clarity_suggest.details.cannot_render.engine_failed", named),
                ChainAuditionTwin.IncompleteKey => Lexicon.Get("audio.clarity_suggest.details.cannot_render.render_incomplete", named),
                _ => Lexicon.Get("audio.clarity_suggest.details.cannot_render.render_failed"),
            };
        }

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
