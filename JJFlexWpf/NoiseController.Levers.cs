using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    public sealed partial class NoiseController
    {
        // ────────────────────────────────────────────────────────────────
        //  Levers
        // ────────────────────────────────────────────────────────────────

        /// <summary>The noise floor lever's key (#1019; "strength" until Sprint 49 Track S).</summary>
        public const string FloorKey = "floor";

        /// <summary>The noise floor lever's label key.</summary>
        public const string FloorLabelKey = "audio.noise_surface.lever.floor";

        /// <summary>
        /// THE direction switch for the noise floor (S7, ruled by Noel 2026-11-09
        /// 15:44: Up raises the floor's number, as Captured noise's own Floor
        /// already does). The one place the direction lives: the floor's steps
        /// (the noise layer, the Audio menu), Home and End, every field built from
        /// <see cref="LeverSteps"/> (Home's expander) and the Audio Workshop's
        /// transmit field all consult it. He added "if in practice it doesn't
        /// make sense, all we gotta do is flip it": flipping is this initialiser.
        /// Settable from tests only, to prove every surface follows.
        /// </summary>
        public static bool UpRaisesFloor { get; internal set; } = true;

        /// <summary>The sign of the floor's change for a press: Up (+1) raises the number while <see cref="UpRaisesFloor"/>.</summary>
        internal static int FloorSign(int pressed) => UpRaisesFloor ? Math.Sign(pressed) : -Math.Sign(pressed);

        /// <summary>An engine's noise floor lever: Advanced on an engine that has its own reduction setting (S2).</summary>
        private static NoiseLever FloorLever(DenoiseEngineEntry e, DenoiseDirection direction = DenoiseDirection.Receive) =>
            new(e.Id, FloorKey, FloorLabelKey, NoiseLeverKind.Floor, Advanced: MainSettingOf(e) != null, Direction: direction);

        /// <summary>The engine's own reduction setting when it shows one among its main controls (S2), else null.</summary>
        private static EngineSettingDescriptor? MainSettingOf(DenoiseEngineEntry e) =>
            e.ReductionSetting is string own ? e.Settings.FirstOrDefault(d => d.Name == own && !d.Advanced) : null;

        /// <summary>An engine's noise floor lever wherever it sits (main or Advanced), or null for a radio engine.</summary>
        public NoiseLever? FloorLeverOf(string id, DenoiseDirection direction = DenoiseDirection.Receive) =>
            _catalog.Find(id) is { Side: DenoiseSide.Pc } e ? FloorLever(e, direction) : null;

        /// <summary>
        /// An engine's levers in order: the primary first (a radio engine's
        /// Level; a computer engine's main reduction control), then the normal
        /// levers, then, when asked, the Advanced ones and Listen to what was
        /// removed. A lever that means nothing at the moment (NR2's trained
        /// values while the gain curve is not Trained) is left out.
        /// </summary>
        /// <remarks>
        /// The main reduction control (#1019, S2): RNNoise and NR2 have no
        /// setting of their own, so the noise floor is their first lever.
        /// DeepFilterNet3, NR4, NNR and Captured noise lead with their own
        /// (<see cref="DenoiseEngineEntry.ReductionSetting"/>) and carry the floor
        /// first among their Advanced levers, so the noise layer (which starts on
        /// lever 0) never lands on a model or on the floor by surprise.
        /// </remarks>
        public IReadOnlyList<NoiseLever> Levers(string id, bool includeAdvanced) => Levers(id, includeAdvanced, DenoiseDirection.Receive);

        /// <summary>
        /// An engine's levers in one direction (Sprint 49 Track H2). Receive is
        /// <see cref="Levers(string, bool)"/>. Transmit lists the same levers of
        /// an engine the transmit chain offers, each carrying the transmit
        /// direction, and none for an engine it does not offer (a radio engine,
        /// Captured noise, a blanker). Transmit has no per-engine Listen to what
        /// was removed: its listening tool is the gate's "Listen to cleanup",
        /// which hears the whole chain (design part seven).
        /// </summary>
        public IReadOnlyList<NoiseLever> Levers(string id, bool includeAdvanced, DenoiseDirection direction)
        {
            var e = _catalog.Find(id);
            var list = new List<NoiseLever>();
            if (e == null) return list;
            if (direction == DenoiseDirection.Transmit && !OffersTransmit(e)) return list;
            if (e.Side == DenoiseSide.Radio)
            {
                if (e.Level != null) list.Add(new NoiseLever(id, "level", "audio.noise_surface.lever.level", NoiseLeverKind.RadioLevel));
                return list;
            }
            var floor = FloorLever(e, direction);
            var main = MainSettingOf(e);
            if (main == null) list.Add(floor);
            else list.Add(new NoiseLever(id, main.Name, main.LabelKey, NoiseLeverKind.Setting, main, Direction: direction));
            foreach (var d in e.Settings.Where(d => !d.Advanced && d != main && Shown(e, d, direction)))
                list.Add(new NoiseLever(id, d.Name, d.LabelKey, NoiseLeverKind.Setting, d, Direction: direction));
            if (includeAdvanced)
            {
                if (floor.Advanced) list.Add(floor);
                foreach (var d in e.Settings.Where(d => d.Advanced && Shown(e, d, direction)))
                    list.Add(new NoiseLever(id, d.Name, d.LabelKey, NoiseLeverKind.Setting, d, Advanced: true, Direction: direction));
                if (direction == DenoiseDirection.Receive)
                    list.Add(new NoiseLever(id, "listen_removed", "audio.noise_surface.lever.listen_removed", NoiseLeverKind.ListenRemoved, Advanced: true));
            }
            return list;
        }

        /// <summary>Whether an engine has any Advanced lever: the floor of an engine with its own reduction setting, its Advanced settings, or listening to the removed audio.</summary>
        public bool HasAdvancedLevers(string id) => Levers(id, includeAdvanced: true).Any(l => l.Advanced);

        /// <summary>Whether an engine has any Advanced lever in a direction (the Transmit menu's "Advanced settings..." row).</summary>
        public bool HasAdvancedLevers(string id, DenoiseDirection direction) => Levers(id, includeAdvanced: true, direction).Any(l => l.Advanced);

        /// <summary>
        /// Whether the Audio menu offers this engine an Advanced settings row: a
        /// computer engine in this build (it has a factory) with any Advanced lever
        /// (repair round 5, Codex's fourth check). An engine not in this version
        /// (NVIDIA noise reduction until #768's build) still lists Advanced levers, but nothing it
        /// opens can run, so it gets no row. Availability on this computer (a
        /// missing library) does not remove the row: nothing is greyed or hidden
        /// for availability (#726, ruling 5).
        /// </summary>
        public bool OffersAdvancedRow(string id) =>
            _catalog.Find(id) is { Side: DenoiseSide.Pc, Factory: not null } && HasAdvancedLevers(id);

        private bool Shown(DenoiseEngineEntry e, EngineSettingDescriptor d, DenoiseDirection direction = DenoiseDirection.Receive)
        {
            if (d.ShownWhen is not (string setting, string choice)) return true;
            var slot = SlotFor(e, direction);
            if (slot == null) return false;
            try { return slot.GetSetting(e.Id, setting).Choice == choice; }
            catch (ArgumentException) { return false; }
        }

        /// <summary>The options a choice lever offers here: NNR's model offers only the two CW models in CW (ruled 2026-11-04 20:23).</summary>
        public IReadOnlyList<EngineSettingOption> OptionsFor(NoiseLever lever)
        {
            var options = lever.Descriptor?.Options ?? Array.Empty<EngineSettingOption>();
            // The CW rule is receive's: transmit bypasses its chain in CW (part seven).
            if (lever.EngineId == "nnr" && lever.Key == "model" && lever.Direction == DenoiseDirection.Receive)
            {
                if (CurrentGroup == NoiseModeGroup.Cw) return options.Where(o => NoiseModeRules.IsCwModel(o.Name)).ToList();
            }
            return options;
        }

        /// <summary>
        /// An option's text as every list shows it: its label, with its
        /// availability marker when it cannot run here (#1019: an RNNoise model
        /// whose library is missing is listed and marked, never hidden, the way
        /// <see cref="MarkedName"/> marks an engine).
        /// </summary>
        public string OptionText(EngineSettingOption option)
        {
            string label = Lexicon.Get(option.LabelKey);
            if (option.Probe is not { } probe) return label;
            var reason = SafeProbe(probe, option.Name);
            if (reason == Unavailability.None) return label;
            return Marked(label, Lexicon.Get(DenoiseEngineCatalog.UnavailabilityKey(reason)));
        }

        /// <summary>The option a choice lever holds now, or null.</summary>
        private EngineSettingOption? ChosenOption(NoiseLever lever)
        {
            string? choice = ChoiceOf(lever);
            return lever.Descriptor?.Options?.FirstOrDefault(o => o.Name == choice);
        }

        /// <summary>Run an option's probe, a throw reading as a failed start.</summary>
        private static Unavailability SafeProbe(Func<Unavailability> probe, string what)
        {
            try { return probe(); }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("NoiseController: probe for " + what + " threw " + ex.Message); return Unavailability.InitFailed; }
        }

        /// <summary>A lever's value as a number on its own scale (a level, a percent, decibels, Depth); null for a choice.</summary>
        public double? NumberOf(NoiseLever lever)
        {
            var e = _catalog.Find(lever.EngineId);
            if (e == null) return null;
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel:
                    return ReadRadioLevel(e);
                case NoiseLeverKind.Floor:
                    return SlotFor(e, lever.Direction) is { } s ? NoiseFloor.FromStrength(s.GetStrength(e.Id)) : null;
                case NoiseLeverKind.ListenRemoved:
                    return SlotFor(e)?.ListenToRemoved == true ? 1 : 0;
                default:
                    if (SlotFor(e, lever.Direction) is not { } slot || lever.Descriptor is not { } d || d.Kind == EngineSettingKind.Choice) return null;
                    double v = slot.GetSetting(e.Id, d.Name).Number;
                    return ToShown(lever, v);
            }
        }

        /// <summary>A choice lever's current choice name, or null.</summary>
        public string? ChoiceOf(NoiseLever lever)
        {
            var e = _catalog.Find(lever.EngineId);
            if (e == null || lever.Descriptor is not { Kind: EngineSettingKind.Choice } d || SlotFor(e, lever.Direction) is not { } slot) return null;
            return slot.GetSetting(e.Id, d.Name).Choice;
        }

        private static bool IsPercent(EngineSettingDescriptor d) =>
            d.Name is "subtraction_amount" or "spectral_floor" or "smoothing" or "whitening" or "masking_depth" or "suppression"
                or NvidiaNoiseEngine.StrengthSetting;

        private static double ToShown(NoiseLever lever, double v)
        {
            if (lever.Inverted) return -v;
            if (lever.Descriptor is { } d && IsPercent(d)) return Math.Round(v * 100);
            return v;
        }

        private static double FromShown(NoiseLever lever, double shown)
        {
            if (lever.Inverted) return -shown;
            if (lever.Descriptor is { } d && IsPercent(d)) return Math.Round(shown / 100, 6);
            return shown;
        }

        /// <summary>The unit key a lever's number is spoken with, or null.</summary>
        public static string? UnitOf(NoiseLever lever) => lever.Kind switch
        {
            NoiseLeverKind.Floor => "audio.noise_surface.unit.percent",
            NoiseLeverKind.Setting when lever.Descriptor is { } d && IsPercent(d) => "audio.noise_surface.unit.percent",
            NoiseLeverKind.Setting when lever.Descriptor is { UnitKey: "audio.denoise.db" or "audio.unit.decibels" } => "audio.unit.decibels",
            _ => null,
        };

        /// <summary>The lever's value as it is spoken and shown, with its unit at Chatty.</summary>
        public string ValueText(NoiseLever lever, bool withUnit = true)
        {
            if (lever.Kind == NoiseLeverKind.ListenRemoved)
                return Lexicon.Get(NumberOf(lever) == 1 ? "audio.noise_surface.state.on" : "audio.noise_surface.state.off");
            if (lever.Descriptor is { Kind: EngineSettingKind.Choice } d)
            {
                string? choice = ChoiceOf(lever);
                var option = d.Options?.FirstOrDefault(o => o.Name == choice);
                return option != null ? OptionText(option) : choice ?? "";
            }
            double? n = NumberOf(lever);
            if (n == null) return "";
            if (lever.EngineId == "deepfilternet3" && lever.Key == "attenuation_limit_db" && n.Value >= 100)
                return Lexicon.Get("audio.noise_surface.unlimited");
            string number = n.Value.ToString(lever.Descriptor is { Step: < 0.1 } x && !IsPercent(x) ? "0.###" : "0.#", CultureInfo.InvariantCulture);
            return withUnit ? WithUnit(number, UnitOf(lever)) : number;
        }

        /// <summary>
        /// Every value a lever can take, in the order Up walks them (least to
        /// most, except the noise floor while <see cref="UpRaisesFloor"/> is
        /// false), as a field lists them: the number on the lever's own scale
        /// (what <see cref="Set"/> takes) or the choice, and its text with its
        /// unit. A Home field arrows through exactly what the layer's Up and
        /// Down step through.
        /// </summary>
        public IReadOnlyList<(double? Shown, string? Choice, string Text)> LeverSteps(NoiseLever lever)
        {
            var list = new List<(double?, string?, string)>();
            if (_catalog.Find(lever.EngineId) is null) return list;
            if (lever.Descriptor is { Kind: EngineSettingKind.Choice } d)
            {
                foreach (var o in OptionsFor(lever)) list.Add((null, o.Name, OptionText(o)));
                return list;
            }
            EngineSettingValue? at = Edge(lever, -1);
            int guard = 0;
            while (at is { } v && guard++ < 1000)
            {
                double shown = lever.Kind is NoiseLeverKind.RadioLevel or NoiseLeverKind.Floor or NoiseLeverKind.ListenRemoved
                    ? v.Number : ToShown(lever, v.Number);
                list.Add((shown, null, FormatShown(lever, shown)));
                at = Next(lever, v, +1);
            }
            return list;
        }

        /// <summary>A shown number as a field shows it, unit always included ("25 decibels", "unlimited").</summary>
        public string FormatShown(NoiseLever lever, double shown)
        {
            if (lever.Kind == NoiseLeverKind.ListenRemoved)
                return Lexicon.Get(shown == 1 ? "audio.noise_surface.state.on" : "audio.noise_surface.state.off");
            if (lever.EngineId == "deepfilternet3" && lever.Key == "attenuation_limit_db" && shown >= 100)
                return Lexicon.Get("audio.noise_surface.unlimited");
            string number = shown.ToString(lever.Descriptor is { Step: < 0.1 } x && !IsPercent(x) ? "0.###" : "0.#", CultureInfo.InvariantCulture);
            return UnitOf(lever) is string unit ? number + " " + Lexicon.Get(unit) : number;
        }

        /// <summary>Whether an engine's Advanced levers are revealed on Home (remembered per engine).</summary>
        public bool IsAdvanced(string id) => AdvancedShown(id);

        /// <summary>Reveal or hide an engine's Advanced levers on Home, remember it, and say so.</summary>
        public void SetAdvanced(string id, bool on)
        {
            ShowAdvanced(id, on);
            Say(on ? L("audio.noise_surface.advanced_on", ("engine", NameOf(id))) : L("audio.noise_surface.advanced_off"), SpeechSubject.NoiseLevel);
        }

        /// <summary>
        /// Which Advanced sections are open while no radio's settings are loaded
        /// (Sprint 49 Track H2 bench round, item 1; settings are intents): the
        /// list lives in the radio's audio config, which does not exist
        /// disconnected, so Home's Advanced boxes ticked and revealed nothing.
        /// Held here for the session; the config's own list wins once one exists.
        /// </summary>
        private readonly List<string> _advancedWithoutConfig = new();

        private List<string> AdvancedList => _config()?.NoiseAdvancedEngines ?? _advancedWithoutConfig;

        /// <summary>Whether an Advanced section (an engine's, a transmit engine's, or the gate's, by its key) is open, radio or no radio.</summary>
        public bool AdvancedShown(string key) => AdvancedList.Contains(key);

        /// <summary>Open or close an Advanced section by its key, silently; remembered in the radio's config when there is one.</summary>
        public void ShowAdvanced(string key, bool on)
        {
            var list = AdvancedList;
            list.Remove(key);
            if (on) list.Add(key);
            if (_config() != null) _persist();
        }

        /// <summary>
        /// The engine's Delay readout (#873): what the running engine delays
        /// the audio by, from its own latency; a helper engine's expected
        /// figure until it runs; empty for a radio engine.
        /// </summary>
        public string DelayText(string id) => DelayText(id, DenoiseDirection.Receive);

        /// <summary>The Delay readout in a direction: a transmit engine's own slot, its own figure (Sprint 49 Track H2).</summary>
        public string DelayText(string id, DenoiseDirection direction)
        {
            if (!HasDelay(id, out int? ms, direction)) return "";
            return ms == null ? Lexicon.Get("audio.noise_surface.delay_unknown") : Lexicon.Get("audio.noise_surface.delay", ("ms", ms.Value));
        }

        /// <summary>
        /// The same figure without the word "Delay", for a row that already
        /// names what it is a delay of (Settings, Advanced, Measured delays:
        /// "NR2: about 105 milliseconds", follow-up round 5); empty for a
        /// radio engine.
        /// </summary>
        public string DelayFigure(string id)
        {
            if (!HasDelay(id, out int? ms)) return "";
            return ms == null ? Lexicon.Get("audio.noise_surface.delay_figure_unknown") : Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ms.Value));
        }

        // ── The shared receive delay (#873, Sprint 49 Track P) ──

        /// <summary>
        /// The figures running banks reported, by engine and model, so a helper
        /// model that opened once keeps its exact figure after it stops. Written
        /// on the control side only, whenever a readout or a plan reads a
        /// running bank; never by the audio thread.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Id, string Model), int> _measuredDelays = new();

        /// <summary>
        /// A computer engine's receive delay in samples, in a model (null: the
        /// model it is set to now): the running bank's own figure when that bank
        /// is this engine in this model, built from today's choice (remembered for
        /// later, so a helper model keeps its exact figure after it stops); else
        /// the last figure a running bank reported this session; else the
        /// catalog's expected one; null when none is known yet.
        /// </summary>
        internal int? ReceiveFigureSamples(string id, string? model)
        {
            var e = _catalog.Find(id);
            if (e == null || e.Side != DenoiseSide.Pc) return null;
            string? now = CurrentModel(id);
            model ??= now;
            if (SlotFor(e) is { } slot && string.Equals(model, now, StringComparison.Ordinal))
            {
                int live = slot.CurrentLatencySamples(id);
                if (live > 0) { _measuredDelays[(id, model ?? "")] = live; return live; }
            }
            return _measuredDelays.TryGetValue((id, model ?? ""), out int seen) ? seen : ReceiveSharedDelay.ExpectedSamples(id, model);
        }

        /// <summary>The favourites of a family that are computer engines: <see cref="ReceiveSharedDelay.SetFor"/>'s assumption, before outliers are taken out.</summary>
        public IReadOnlyList<ReceiveSharedDelay.Member> SharedDelayCandidates(DenoiseFamily family) =>
            ReceiveSharedDelay.SetFor(_catalog, Favourites, family);

        /// <summary>
        /// A family's plan: its favourites without the outliers
        /// (<see cref="ReceiveSharedDelay.OutlierSamples"/>), and the shared delay
        /// of what remains. Built on the control side, never the audio thread.
        /// </summary>
        public SharedDelayPlan SharedDelayPlanFor(DenoiseFamily family, out IReadOnlyList<ReceiveSharedDelay.Member> outliers) =>
            ReceiveSharedDelay.PlanFor(SharedDelayCandidates(family), m => ReceiveFigureSamples(m.EngineId, m.Model), out outliers);

        /// <summary>The engines that set a family's shared delay: its favourites, outliers removed.</summary>
        public IReadOnlyList<ReceiveSharedDelay.Member> SharedDelaySet(DenoiseFamily family) => SharedDelayPlanFor(family, out _).Members;

        /// <summary>A family's shared receive delay in samples: the largest figure in its set; 0 for an empty set.</summary>
        public int SharedDelaySamples(DenoiseFamily family) => SharedDelayPlanFor(family, out _).Samples;

        /// <summary>Whether this engine, in the model it is set to now, is in its family's shared set.</summary>
        public bool InSharedDelaySet(string id) =>
            _catalog.Find(id) is { Side: DenoiseSide.Pc, Family: { } family }
            && SharedDelayPlanFor(family, out _).Contains(id, CurrentModel(id));

        /// <summary>
        /// Plays the Beep switch's sound. A test gives its own, so no test makes a sound.
        /// </summary>
        internal Action SwitchBeep { get; set; } = EarconPlayer.NoiseSwitchBeep;

        /// <summary>
        /// The sentence for one receive computer engine taking over from another
        /// (#873, ruled 2026-11-08 12:57, three independent switches): spoken only
        /// while the Speech switch is on, which silences this sentence and nothing
        /// else; and the Beep, while its switch is on. The Mute switch acts in the
        /// slot itself, on the audio.
        /// </summary>
        private void SayEngineSwitch(string sentence)
        {
            var config = _config();
            if (config?.NoiseSwitchBeep == true)
            {
                try { SwitchBeep(); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("NoiseController: the switch beep failed: " + ex.Message); }
            }
            if (config?.NoiseSwitchSpeech != false) Say(sentence, SpeechSubject.NoiseEngineSwitch);
        }

        /// <summary>
        /// Hand each receive slot its family's plan (#873, Sprint 49 Track P). The
        /// slot reads it on the audio thread when it turns on and at a switch.
        /// Called when the favourites change, when an engine is chosen, and when a
        /// slot reports a new engine running (its measured figure is known then).
        /// </summary>
        public void PublishSharedDelays()
        {
            foreach (var family in new[] { DenoiseFamily.Spectral, DenoiseFamily.Neural })
                if (SlotOf(family) is { } slot) slot.SharedPlan = SharedDelayPlanFor(family, out _);
        }

        /// <summary>
        /// Settings, Advanced, Measured delays: one row for a computer engine
        /// (Noel 2026-11-04 19:57: "the adjusted delay vs. individual delays"):
        /// its own delay, and its family's shared delay with how much padding it
        /// costs this engine; or, outside the set, the shared figure it is not
        /// held to; or, with no set, its own delay alone, worded exactly as
        /// before the shared delay existed (nothing is padded then). Empty for a
        /// radio engine.
        /// </summary>
        public string SharedDelayRow(string id)
        {
            var e = _catalog.Find(id);
            if (e == null || e.Side != DenoiseSide.Pc || e.Family is not { } family) return "";
            int? own = ReceiveFigureSamples(id, null);
            string ownText = own is int o ? Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ReceiveSharedDelay.Milliseconds(o)))
                : Lexicon.Get("audio.noise_surface.delay_figure_unknown");
            // The engine a slot is processing right now is described by the delay
            // it is ACTUALLY held at, not by the plan just calculated (repair 1,
            // B2): a new plan reaches it at its next safe point, and until then
            // the slot still holds the old figure. Every other engine is described
            // by the plan, which is what it will be held at when chosen.
            if (SlotFor(e) is { } running && running.ProcessingEngineId == id && running.HeldSamples is int held && held >= 0)
            {
                string heldText = Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ReceiveSharedDelay.Milliseconds(held)));
                string heldMore = own is int ownNow
                    ? Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ReceiveSharedDelay.Milliseconds(Math.Max(0, held - ownNow))))
                    : Lexicon.Get("audio.noise_advanced.difference_unknown");
                return Lexicon.Get("audio.noise_advanced.delay_line_shared", ("engine", NameOf(id)), ("delay", ownText), ("shared", heldText), ("more", heldMore));
            }
            bool runningUnheld = SlotFor(e) is { } slotNow && slotNow.ProcessingEngineId == id;
            var plan = SharedDelayPlanFor(family, out var outliers);
            if (outliers.Any(m => m.EngineId == id && (m.Model == null || m.Model == CurrentModel(id))))
                return Lexicon.Get("audio.noise_advanced.delay_line_outlier", ("engine", NameOf(id)), ("delay", ownText));
            if (plan.Members.Count == 0)
                return Lexicon.Get("audio.noise_advanced.delay_line", ("engine", NameOf(id)), ("delay", ownText));
            int shared = plan.Samples;
            string sharedText = Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ReceiveSharedDelay.Milliseconds(shared)));
            // Running and held at nothing, though the new plan includes it: it is
            // not held at the shared figure yet, so it reads as outside (B2).
            if (!plan.Contains(id, CurrentModel(id)) || runningUnheld)
                return Lexicon.Get("audio.noise_advanced.delay_line_outside", ("engine", NameOf(id)), ("delay", ownText), ("shared", sharedText));
            string more = own is int mine
                ? Lexicon.Get("audio.noise_surface.delay_figure", ("ms", ReceiveSharedDelay.Milliseconds(Math.Max(0, shared - mine))))
                : Lexicon.Get("audio.noise_advanced.difference_unknown");
            return Lexicon.Get("audio.noise_advanced.delay_line_shared", ("engine", NameOf(id)), ("delay", ownText), ("shared", sharedText), ("more", more));
        }

        /// <summary>Whether an engine has a delay to show, and the figure in milliseconds when one is known.</summary>
        private bool HasDelay(string id, out int? ms, DenoiseDirection direction = DenoiseDirection.Receive)
        {
            ms = null;
            var e = _catalog.Find(id);
            if (e == null || e.Side == DenoiseSide.Radio) return false;
            if (direction == DenoiseDirection.Transmit && !OffersTransmit(e)) return false;
            // Measured only when the running bank was built from today's choice: a
            // model chosen while no audio flows has not been carried in yet. One
            // read of one snapshot, so the engine, its build and the delay are the
            // same bank's even during a swap (repair round 5).
            int samples = SlotFor(e, direction)?.CurrentLatencySamples(id) ?? 0;
            if (samples > 0)
                ms = (int)Math.Round(samples / 48.0);
            else
            {
                string? model = e.Settings.Any(d => d.Name == "model") ? SlotFor(e, direction)?.GetSetting(id, "model").Choice : null;
                ms = DenoiseEngineCatalog.ExpectedHelperDelayMs(id, model) ?? DenoiseEngineCatalog.ExpectedEngineDelayMs(id, model);
            }
            return true;
        }

        /// <summary>
        /// The lexicon key of a lever's Ctrl+F1 line. The noise floor and Listen to
        /// what was removed share one line each; a radio level has one per
        /// engine (NR Filter's is a held intent; the rest are the radio's own, #1012); every setting has its own.
        /// </summary>
        public static string HelpKey(NoiseLever lever) => lever.Kind switch
        {
            NoiseLeverKind.Floor => "audio.noise_help.floor",
            NoiseLeverKind.ListenRemoved => "audio.noise_help.listen_removed",
            NoiseLeverKind.RadioLevel => "audio.noise_help.level." + lever.EngineId,
            _ => "audio.noise_help." + lever.EngineId + "." + lever.Key,
        };

        /// <summary>Feature Availability's reason for a computer engine, as a whole lexicon key (never built by concatenation, so the coverage scan can see it).</summary>
        private static string AvailabilityReasonKey(Unavailability reason) => reason switch
        {
            Unavailability.LibraryMissing => "audio.noise_availability.reason.librarymissing",
            Unavailability.ModelMissing => "audio.noise_availability.reason.modelmissing",
            Unavailability.HelperNotRunning => "audio.noise_availability.reason.helpernotrunning",
            Unavailability.HelperMissing => "audio.noise_availability.reason.helpermissing",
            Unavailability.HelperVersionMismatch => "audio.noise_availability.reason.helperversionmismatch",
            Unavailability.NoSupportedGpu => "audio.noise_availability.reason.nosupportedgpu",
            Unavailability.GpuTooOld => "audio.noise_availability.reason.gputooold",
            Unavailability.NotDownloaded => "audio.noise_availability.reason.notdownloaded",
            Unavailability.LicenceNotAccepted => "audio.noise_availability.reason.licencenotaccepted",
            Unavailability.NotOn32Bit => "audio.noise_availability.reason.noton32bit",
            Unavailability.CardLost => "audio.noise_availability.reason.cardlost",
            Unavailability.DriverTooOld => "audio.noise_availability.reason.drivertooold",
            Unavailability.RuntimeMissing => "audio.noise_availability.reason.runtimemissing",
            Unavailability.RuntimeTooOld => "audio.noise_availability.reason.runtimetooold",
            _ => "audio.noise_availability.reason.initfailed",
        };

        /// <summary>The lever's spoken name.</summary>
        public string LeverName(NoiseLever lever) => Lexicon.Get(lever.LabelKey);

        /// <summary>
        /// Move a lever one step up (+1) or down (-1), say the new value, and
        /// journal it. At an end the lever stays and says so. A radio level
        /// whose engine is gated refuses with the switch's own ladder.
        /// </summary>
        public void Adjust(NoiseLever lever, int direction, string source) => Move(lever, source, current => Next(lever, current, direction), direction);

        /// <summary>Place a lever at its least (-1) or most (+1) value: Home and End.</summary>
        public void Place(NoiseLever lever, int edge, string source) => Move(lever, source, _ => Edge(lever, edge), edge);

        /// <summary>Set a lever to a shown number (a Home value field) or a choice name.</summary>
        public void Set(NoiseLever lever, double? shown, string? choice, string source) =>
            Move(lever, source, _ => choice != null ? new EngineSettingValue(0, choice)
                : lever.Kind is NoiseLeverKind.RadioLevel or NoiseLeverKind.Floor ? new EngineSettingValue(shown ?? 0)
                : new EngineSettingValue(FromShown(lever, shown ?? 0)), 0);

        /// <summary>
        /// What a number typed in the noise layer sets on a lever (#778), on the
        /// scale the lever is said in, or null for a lever with no number. Set
        /// through <see cref="Set"/>'s road, on to a value the lever takes.
        /// </summary>
        public TypedNumberTarget? TypedNumber(NoiseLever lever, string source)
        {
            if (_catalog.Find(lever.EngineId) is not { } e) return null;
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel:
                    return new() { Min = e.Level!.Min, Max = e.Level.Max, Set = v => Set(lever, v, null, source) };
                case NoiseLeverKind.Floor:
                    return new() { Min = NoiseFloor.Min, Max = NoiseFloor.Max, Set = v => Set(lever, v, null, source) };
                case NoiseLeverKind.Setting when lever.Descriptor is { Kind: not EngineSettingKind.Choice } d:
                    double a = ToShown(lever, d.Edge(-1).Number), b = ToShown(lever, d.Edge(+1).Number);
                    bool whole = IsPercent(d) || (d.Stops?.All(s => s == Math.Floor(s)) ?? d.Step == Math.Floor(d.Step));
                    return new()
                    {
                        Min = Math.Min(a, b), Max = Math.Max(a, b), Decimals = !whole,
                        Set = v => Move(lever, source, _ => d.Snap(new EngineSettingValue(FromShown(lever, v))), 0),
                    };
                default:
                    return null;
            }
        }

        private EngineSettingValue? Next(NoiseLever lever, EngineSettingValue current, int direction)
        {
            var e = _catalog.Find(lever.EngineId)!;
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel:
                {
                    int v = (int)current.Number, next = e.Level!.Step(v, direction);
                    return next == v ? null : new EngineSettingValue(next);
                }
                case NoiseLeverKind.Floor:
                {
                    double next = Math.Clamp(current.Number + NoiseFloor.Step * FloorSign(direction), NoiseFloor.Min, NoiseFloor.Max);
                    return next == current.Number ? null : new EngineSettingValue(next);
                }
                case NoiseLeverKind.ListenRemoved:
                {
                    // A switch with two ends, not a toggle (repair round 1):
                    // Up turns it on, Down turns it off, and at an end it
                    // stays and says so, like every other lever. A toggle
                    // here never reached an end, so a field built from the
                    // steps listed Off and On a thousand times.
                    double next = direction > 0 ? 1 : 0;
                    return next == current.Number ? null : new EngineSettingValue(next);
                }
                default:
                {
                    var d = lever.Descriptor!;
                    if (d.Kind == EngineSettingKind.Choice)
                    {
                        var options = OptionsFor(lever);
                        int at = options.ToList().FindIndex(o => o.Name == current.Choice);
                        int next = at + Math.Sign(direction);
                        if (at < 0) next = direction > 0 ? 0 : options.Count - 1;
                        if (next < 0 || next >= options.Count) return null;
                        return new EngineSettingValue(0, options[next].Name);
                    }
                    var raw = d.StepFrom(current, lever.Inverted ? -direction : direction);
                    return raw;
                }
            }
        }

        private EngineSettingValue Edge(NoiseLever lever, int edge)
        {
            var e = _catalog.Find(lever.EngineId)!;
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel: return new EngineSettingValue(edge < 0 ? e.Level!.Min : e.Level!.Max);
                case NoiseLeverKind.Floor: return new EngineSettingValue(FloorSign(edge) < 0 ? NoiseFloor.Min : NoiseFloor.Max);
                case NoiseLeverKind.ListenRemoved: return new EngineSettingValue(edge < 0 ? 0 : 1);
                default:
                    var d = lever.Descriptor!;
                    if (d.Kind == EngineSettingKind.Choice)
                    {
                        var options = OptionsFor(lever);
                        return options.Count == 0 ? d.Default : new EngineSettingValue(0, (edge < 0 ? options[0] : options[^1]).Name);
                    }
                    return d.Edge(lever.Inverted ? -edge : edge);
            }
        }

        /// <summary>The value a lever holds, in the form <see cref="Next"/> works on: a radio level or the floor as shown, a setting raw.</summary>
        private EngineSettingValue Raw(NoiseLever lever)
        {
            var e = _catalog.Find(lever.EngineId)!;
            return lever.Kind switch
            {
                NoiseLeverKind.RadioLevel => new EngineSettingValue(ReadRadioLevel(e) ?? e.Level!.Min),
                NoiseLeverKind.Floor => new EngineSettingValue(NumberOf(lever) ?? NoiseFloor.DefaultFloor(e.Id, lever.Direction)),
                NoiseLeverKind.ListenRemoved => new EngineSettingValue(NumberOf(lever) ?? 0),
                _ => SlotFor(e, lever.Direction)!.GetSetting(e.Id, lever.Descriptor!.Name),
            };
        }

        private void Move(NoiseLever lever, string source, Func<EngineSettingValue, EngineSettingValue?> to, int direction)
        {
            using var oneUtterance = OneUtterance();
            using var ownedRx = OwnRx(source); // the layer's own receive change, for its Escape (#1150)
            var e = _catalog.Find(lever.EngineId);
            if (e == null || RefuseNotHere(e, lever.Direction)) return;
            Point(e.Id, lever.Direction);
            if (lever.Direction == DenoiseDirection.Transmit) { MoveTransmit(lever, e, source, to, direction); return; }
            if (e.Side == DenoiseSide.Radio)
            {
                var r = _radio();
                if (r == null) { NoRadio(); return; }
                if (RefuseRadio(e, r)) return;
                // The step is computed from what the slice holds now: the
                // slice the radio READS, reconciled before the value is read,
                // not only before it is written (repair round 3).
                FollowActiveSlice();
            }
            else if (SlotFor(e) == null) { NoRadio(); return; }

            var before = Raw(lever);
            var after = to(before);
            if (after == null)
            {
                string end = direction > 0 ? "audio.noise_surface.lever_most" : "audio.noise_surface.lever_least";
                Say(L(end, ("lever", LeverName(lever)), ("value", ValueText(lever))), SpeechSubject.NoiseLevel);
                return;
            }
            if (!Write(lever, e, after.Value, source))
            {
                Say(L("audio.noise_surface.lever_refused", ("lever", LeverName(lever))), SpeechSubject.NoiseLevel);
                return;
            }
            if (lever.Kind == NoiseLeverKind.RadioLevel) SayLevelOnceAnswered(lever, e, _radio()!);
            else SpeakLever(lever, e, before.Choice);
        }

        // Only another write of this same engine can supersede its answer.
        private readonly Dictionary<string, IDisposable> _levelAnswers = new();

        private void ClearLevelAnswers()
        {
            foreach (var timer in _levelAnswers.Values) timer.Dispose();
            _levelAnswers.Clear();
            _levelShadow.Clear();
        }

        /// <summary>
        /// Say a radio level once the radio has had time to refuse it (#1553).
        /// A level that still reads as asked is said plainly. FlexLib writes
        /// its own copy first and the radio never acknowledges a level, so that
        /// is all an accepted one can show; a refused one comes straight back
        /// (measured on an 8600, 2026-12-27) and is corrected, here or at the
        /// second look. "Couldn't confirm" is only for a request that never
        /// left the rig's queue.
        /// </summary>
        private void SayLevelOnceAnswered(NoiseLever lever, DenoiseEngineEntry e, INoiseRadio r)
        {
            if (r.LevelAnswerMs <= 0) { SpeakLever(lever, e, null); return; }
            if (!_levelShadow.TryGetValue(e.Id, out var asked)) return;
            var drain = r.LevelWriteDrain;
            long actions = _operatorActions;
            Look(4);

            void Look(int tries)
            {
                int delay = tries < 0 ? 1000 : r.LevelAnswerMs;
                _levelAnswers[e.Id] = _scheduler.After(TimeSpan.FromMilliseconds(delay), () =>
                {
                    _levelAnswers.Remove(e.Id);
                    if (_radio() != r || !ReferenceEquals(asked.Slice, r.SliceIdentity)) return;
                    // Until the request leaves the queue, a level that reads
                    // as before says nothing about a refusal.
                    if (!drain.IsCompletedSuccessfully || !drain.Result)
                    {
                        if (tries > 0) { Look(tries - 1); return; }
                        _levelShadow.Remove(e.Id);   // the next step goes from what the radio holds
                        if (_operatorActions == actions)
                            Say(L("audio.noise_surface.level_unknown", ("engine", NameOf(e.Id))), SpeechSubject.NoiseLevel);
                        return;
                    }

                    if (e.Level!.ReportedBack && r.ReadLevel(e) != asked.Level)
                    {
                        _levelShadow.Remove(e.Id);
                        // A correction still matters after a different action.
                        // Queue it behind that action rather than interrupting,
                        // and take the level sentence that names its engine:
                        // the operator may be on another one by now.
                        bool movedOn = _operatorActions != actions;
                        string correction = L("audio.noise_surface.lever_refused", ("lever", LeverName(lever)))
                            + " " + Lexicon.Get(IsOn(e.Id) ? "audio.noise_surface.level" : "audio.noise_surface.level_off",
                                movedOn ? VerbosityLevel.Chatty : _speaker.Verbosity,
                                ("engine", NameOf(e.Id)), ("value", ValueText(lever)));
                        if (!movedOn) Say(correction, SpeechSubject.NoiseLevel);
                        else SayAfter(correction, SpeechSubject.NoiseLevel);
                        return;
                    }

                    if (tries < 0) return;
                    if (_operatorActions == actions) SpeakLever(lever, e, null);
                    if (e.Level.ReportedBack) Look(-1);
                });
            }
        }

        private bool Write(NoiseLever lever, DenoiseEngineEntry e, EngineSettingValue value, string source)
        {
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel:
                {
                    var r = _radio()!;
                    FollowActiveSlice();
                    int v = Math.Clamp((int)Math.Round(value.Number), e.Level!.Min, e.Level.Max);
                    int? was = ReadRadioLevel(e);
                    if (_levelAnswers.Remove(e.Id, out var previous)) previous.Dispose();
                    r.WriteLevel(e, v);
                    _levelShadow[e.Id] = (v, _clock() + ShadowMs, r.SliceIdentity);
                    NoteRadioTouched(e.Id, level: true);
                    if (!e.Level.ReportedBack && r.Serial.Length > 0) _intents.Set(r.Serial, e.Id, v);
                    NoiseSettingsJournal.Record(NoiseJournalKind.Lever, source, e.Id, "level", was?.ToString() ?? "", v.ToString());
                    return true;
                }
                case NoiseLeverKind.Floor:
                {
                    var slot = SlotFor(e)!;
                    float was = slot.GetStrength(e.Id);
                    slot.SetStrength(e.Id, NoiseFloor.ToStrength(value.Number));
                    NoiseSettingsJournal.Record(NoiseJournalKind.Floor, source, e.Id, FloorKey, FloorText(was), FloorText(slot.GetStrength(e.Id)));
                    _persist();
                    return true;
                }
                case NoiseLeverKind.ListenRemoved:
                {
                    var slot = SlotFor(e)!;
                    slot.ListenToRemoved = value.Number == 1;
                    return true;
                }
                default:
                {
                    var slot = SlotFor(e)!;
                    var d = lever.Descriptor!;
                    var was = slot.GetSetting(e.Id, d.Name);
                    if (!slot.TrySetSetting(e.Id, d.Name, value)) return false;
                    NoiseSettingsJournal.Record(d.Name == "model" ? NoiseJournalKind.Model : NoiseJournalKind.Lever, source, e.Id, d.Name,
                        Describe(was), Describe(value));
                    AfterSettingChanged(e, d, value);
                    _persist();
                    return true;
                }
            }
        }

        /// <summary>A stored Strength as the floor the journal and a preset's before-and-after record (#1019).</summary>
        private static string FloorText(float strength) => NoiseFloor.FromStrength(strength).ToString(CultureInfo.InvariantCulture);
        private static string Describe(EngineSettingValue v) => v.Choice ?? v.Number.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// The lever's name as it reads after the engine's: "RNNoise model" is
        /// "model" there, so the engine is not named twice.
        /// </summary>
        private static string LeverAfterEngine(string engine, string lever) =>
            (lever.StartsWith(engine + " ", StringComparison.CurrentCultureIgnoreCase) ? lever.Substring(engine.Length + 1) : lever).ToLowerInvariant();

        /// <summary>Do two of an engine's models have different delays, as far as is known before either runs?</summary>
        private static bool ModelDelayDiffers(string id, string? from, string? to) =>
            (DenoiseEngineCatalog.ExpectedHelperDelayMs(id, from) ?? DenoiseEngineCatalog.ExpectedEngineDelayMs(id, from))
            != (DenoiseEngineCatalog.ExpectedHelperDelayMs(id, to) ?? DenoiseEngineCatalog.ExpectedEngineDelayMs(id, to));

        private void SpeakLever(NoiseLever lever, DenoiseEngineEntry e, string? choiceBefore)
        {
            string name = Lexicon.Get(e.LabelKey), leverName = LeverName(lever), value = ValueText(lever);
            bool on = IsOn(e.Id);
            // A model that cannot run here is kept as an intent and refused with
            // the reason, exactly as choosing an unavailable engine is (#1019, B3).
            if (lever.Key == "model" && ChosenOption(lever)?.Probe is { } probe && SafeProbe(probe, e.Id) is var reason && reason != Unavailability.None)
            {
                SpeakUnavailable(e, reason, kept: true);
                return;
            }
            if (lever.Kind == NoiseLeverKind.ListenRemoved)
            {
                bool listening = NumberOf(lever) == 1;
                Say(listening ? L("audio.noise_surface.listen_on", ("engine", name)) : L("audio.noise_surface.listen_off"), SpeechSubject.NoiseLevel);
                return;
            }
            string key;
            if (lever.Kind == NoiseLeverKind.RadioLevel) key = on ? "audio.noise_surface.level" : "audio.noise_surface.level_off";
            else if (lever.Key == "model")
                // The delay is only said to have changed between two models that
                // have different ones; the same sentence without it is transmit's.
                key = !on ? "audio.noise_surface.lever_choice_off"
                    : ModelDelayDiffers(e.Id, choiceBefore, ChoiceOf(lever)) ? "audio.noise_surface.lever_model" : "audio.noise_surface.tx.lever_model";
            else if (lever.Descriptor is { Kind: EngineSettingKind.Choice }) key = on ? "audio.noise_surface.lever_choice" : "audio.noise_surface.lever_choice_off";
            else key = on ? "audio.noise_surface.lever" : "audio.noise_surface.lever_off";
            Say(L(key, ("engine", name), ("lever", leverName), ("lever_lower", LeverAfterEngine(name, leverName)), ("value", value)), SpeechSubject.NoiseLevel);
        }

        /// <summary>Say a lever's name and value, changing nothing (the layer's Tab, a Home field gaining focus).</summary>
        public void SpeakLeverName(NoiseLever lever) =>
            Say(L("audio.noise_surface.lever_named", ("lever", LeverName(lever)), ("value", ValueText(lever))),
                lever.Direction == DenoiseDirection.Transmit ? SpeechSubject.TransmitNoiseLevel : SpeechSubject.NoiseLevel);

        private int? ReadRadioLevel(DenoiseEngineEntry e)
        {
            var r = _radio();
            if (r == null || e.Level == null) return null;
            FollowActiveSlice();   // reconcile BEFORE reading (round 3)
            if (LevelShadow(e.Id, r, out int shadowLevel)) return shadowLevel;
            if (!e.Level.ReportedBack && r.Serial.Length > 0 && _intents.Get(r.Serial, e.Id) is int intent)
                return Math.Clamp(intent, e.Level.Min, e.Level.Max);
            return Math.Clamp(r.ReadLevel(e), e.Level.Min, e.Level.Max);
        }

        // ── The layer's lever cursor ──

        /// <summary>The lever the layer's arrows adjust, or null when no engine has been touched or the engine has no lever.</summary>
        public NoiseLever? CurrentLever
        {
            get
            {
                if (CurrentInLayerDirection is not string at) return null;
                var levers = Levers(at, includeAdvanced: true, LayerDirection);
                if (levers.Count == 0) return null;
                return levers[Math.Clamp(CurrentLeverIndex, 0, levers.Count - 1)];
            }
        }

        /// <summary>Tab and Shift+Tab: move to the current engine's next or previous lever (Advanced included) and say its name and value. Wraps.</summary>
        public void NextLever(int direction)
        {
            if (CurrentInLayerDirection is not string at) { Say(L(NoEngineYetKey), LayerSubject(SpeechSubject.NoiseLevel)); return; }
            var levers = Levers(at, includeAdvanced: true, LayerDirection);
            if (levers.Count == 0) { Say(NoLeversSentence(at), LayerSubject(SpeechSubject.NoiseLevel)); return; }
            CurrentLeverIndex = ((CurrentLeverIndex + direction) % levers.Count + levers.Count) % levers.Count;
            SpeakLeverName(levers[CurrentLeverIndex]);
        }

        /// <summary>Up and Down on the current lever.</summary>
        public void AdjustCurrent(int direction, string source)
        {
            if (CurrentLever is { } lever) { Adjust(lever, direction, source); return; }
            Say(CurrentInLayerDirection is not string at ? L(NoEngineYetKey) : NoLeversSentence(at), LayerSubject(SpeechSubject.NoiseLevel));
        }

        /// <summary>Home and End on the current lever.</summary>
        public void PlaceCurrent(int edge, string source)
        {
            if (CurrentLever is { } lever) { Place(lever, edge, source); return; }
            Say(CurrentInLayerDirection is not string at ? L(NoEngineYetKey) : NoLeversSentence(at), LayerSubject(SpeechSubject.NoiseLevel));
        }

        /// <summary>
        /// Backspace (#1553, ruled 2026-12-27): the level the arrows are on goes
        /// back to its default, and nothing else moves. A radio level has no
        /// known default, so it says why and writes nothing, as
        /// <see cref="ReturnToDefaults"/> does.
        /// </summary>
        public void ReturnCurrentToDefault(string source)
        {
            if (CurrentLever is not { } lever)
            {
                Say(CurrentInLayerDirection is not string at ? L(NoEngineYetKey) : NoLeversSentence(at), LayerSubject(SpeechSubject.NoiseLevel));
                return;
            }
            var e = _catalog.Find(lever.EngineId)!;
            if (lever.Kind == NoiseLeverKind.RadioLevel) { SayNoRadioDefault(NameOf(e.Id)); return; }
            Move(lever, source, _ => lever.Kind switch
            {
                NoiseLeverKind.Floor => new EngineSettingValue(NoiseFloor.DefaultFloor(e.Id, lever.Direction)),
                NoiseLeverKind.ListenRemoved => new EngineSettingValue(0),
                _ when lever.Direction == DenoiseDirection.Transmit => lever.Descriptor!.Default,
                // As Return to defaults: in CW the model is the CW rule's pick.
                _ when e.Id == "nnr" && lever.Key == "model" && CurrentGroup == NoiseModeGroup.Cw => new EngineSettingValue(0, ChooseCwModel(source).Model),
                _ => DefaultFor(e, lever.Descriptor!),
            }, 0);
        }

        /// <summary>The radio reports no factory level, so there is none to return to (open fact 16); nothing is written.</summary>
        public void SayNoRadioDefault(string name) =>
            Say(L("audio.noise_surface.defaults_radio", ("engine", name)), SpeechSubject.NoiseDefaults);

        /// <summary>
        /// What the layer says for an engine with no lever: the general "a switch,
        /// nothing to adjust", or, for a switch whose level the radio library no
        /// longer offers (NR Filter since FlexLib 4.3.19), that engine's own
        /// sentence (<see cref="DenoiseEngineEntry.NoLevelKey"/>).
        /// </summary>
        private string NoLeversSentence(string id) =>
            L(_catalog.Find(id)?.NoLevelKey ?? "audio.noise_surface.no_levers", ("engine", NameOf(id)));

        /// <summary>Clear every slot's Listen to what was removed (the layer or expander was left; a connect). Never saved on.</summary>
        public void ClearListening()
        {
            if (_pipeline() is { } p) { p.SpectralSlot.ListenToRemoved = false; p.NeuralSlot.ListenToRemoved = false; }
        }

        // ────────────────────────────────────────────────────────────────
        //  Return to defaults (ruled, departure D4)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Whether an engine offers Return to defaults at all: every engine but the switch-only radio ones, which have no level and so no default.</summary>
        public bool OffersDefaults(string id) => _catalog.Find(id) is { } e && !e.IsSwitchOnly;

        /// <summary>
        /// A computer engine: every lever and Strength back to the descriptor
        /// defaults (NR2's tracking to its mode default), the engine left on
        /// or off as it was, one journal entry, one sentence. A radio engine
        /// with a level: no factory level is known anywhere (verified, open
        /// fact 16), so it says why and writes nothing. A switch-only engine:
        /// there is nothing to return.
        /// </summary>
        public void ReturnToDefaults(string id, string source)
        {
            using var oneUtterance = OneUtterance();
            using var ownedRx = OwnRx(source); // the layer's own receive change, for its Escape (#1150)
            var e = _catalog.Find(id);
            if (e == null || RefuseNotHere(e, DenoiseDirection.Receive)) return;
            Current = id;
            string name = Lexicon.Get(e.LabelKey);
            if (e.Side == DenoiseSide.Radio)
            {
                Say(L(e.NoLevelKey ?? (e.IsSwitchOnly ? "audio.noise_surface.defaults_switch" : "audio.noise_surface.defaults_radio"), ("engine", name)), SpeechSubject.NoiseDefaults);
                return;
            }
            var slot = SlotFor(e);
            if (slot == null) { NoRadio(); return; }
            var changes = new List<NoiseJournalChange>();
            var said = new List<string>();
            float strength = DefaultStrength(id);
            if (Math.Abs(slot.GetStrength(id) - strength) > 0.0001)
                changes.Add(new NoiseJournalChange(id, FloorKey, FloorText(slot.GetStrength(id)), FloorText(strength)));
            slot.SetStrength(id, strength);
            // Why the CW model rule chose, when it chose a model this entry changes:
            // carried in the one compound entry's label, never a second entry
            // (Sprint 49 Track N2 repair 1, Codex's F3).
            string? cwModelWhy = null;
            foreach (var d in e.Settings)
            {
                var target = DefaultFor(e, d);
                string? why = null;
                // NNR's model only: in CW it returns to the CW model the rule picks.
                // RNNoise's model has no CW rule (#1015, nothing ruled) and returns to its default.
                if (e.Id == "nnr" && d.Name == "model" && CurrentGroup == NoiseModeGroup.Cw)
                {
                    var chosen = ChooseCwModel(source);
                    target = new EngineSettingValue(0, chosen.Model);
                    why = chosen.Why;
                }
                var was = slot.GetSetting(id, d.Name);
                if (!Same(was, target))
                {
                    slot.TrySetSetting(id, d.Name, target);
                    changes.Add(new NoiseJournalChange(id, d.Name, Describe(was), Describe(target)));
                    cwModelWhy ??= why;
                }
            }
            NoiseSettingsJournal.Record(new NoiseJournalEntry(NoiseJournalKind.ReturnToDefaults, source, false, changes,
                cwModelWhy == null ? name : name + "; CW model: " + cwModelWhy));
            if (e.Id == "nr2") RememberNr2Tracking();
            _persist();
            foreach (var lever in Levers(id, includeAdvanced: false))
                said.Add(LeverName(lever).ToLowerInvariant() + " " + ValueText(lever));
            // The floor was always reset above; where it is an Advanced lever
            // (an engine with its own reduction setting) it was not named, so
            // the sentence left out a change it made (Track E follow-up E2,
            // ruled S11; heard on the Track S walk). Placeholder for Codex.
            if (FloorLeverOf(id) is { Advanced: true } advancedFloor)
                said.Add(L("audio.noise_surface.defaults_floor", ("value", ValueText(advancedFloor))));
            Say(L("audio.noise_surface.defaults", ("engine", name), ("values", string.Join(", ", said))), SpeechSubject.NoiseDefaults);
        }

        private EngineSettingValue DefaultFor(DenoiseEngineEntry e, EngineSettingDescriptor d) =>
            e.Id == "nr2" && d.Name == "noise_estimator" && CurrentGroup == NoiseModeGroup.Cw
                ? new EngineSettingValue(0, NoiseModeRules.Nr2CwTrackingDefault) : d.Default;

        private static bool Same(EngineSettingValue a, EngineSettingValue b) =>
            string.Equals(a.Choice, b.Choice, StringComparison.Ordinal) && (a.Choice != null || Math.Abs(a.Number - b.Number) < 1e-9);

        /// <summary>A receive slot's stored Strength default per engine, from the one source (<see cref="NoiseFloor.DefaultStrength"/>, ruled S3 2026-11-09).</summary>
        public static float DefaultStrength(string id) => NoiseFloor.DefaultStrength(id, DenoiseDirection.Receive);

        // ────────────────────────────────────────────────────────────────
        //  Say what is active
        // ────────────────────────────────────────────────────────────────

        /// <summary>The summary every road speaks: the Space key, the menu item, Home's Active readout.</summary>
        public string ActiveSummary()
        {
            var radioItems = new List<string>();
            if (_radio() != null)
                foreach (var e in Engines().Where(e => e.Side == DenoiseSide.Radio && IsOn(e.Id)))
                {
                    string name = Lexicon.Get(e.LabelKey);
                    radioItems.Add(e.Level != null && ReadRadioLevel(e) is int level
                        ? L("audio.noise_surface.active.radio_item", ("engine", name), ("level", level)) : name);
                }
            var pcItems = new List<string>();
            foreach (var family in new[] { DenoiseFamily.Spectral, DenoiseFamily.Neural })
            {
                var slot = SlotOf(family);
                if (slot == null || !slot.Enabled) continue;
                var e = _catalog.Find(slot.ChosenEngineId);
                if (e == null) continue;
                string name = Lexicon.Get(e.LabelKey);
                var normal = Levers(e.Id, includeAdvanced: false).Where(l => l.Kind == NoiseLeverKind.Setting).ToList();
                var details = normal.Select(l => l.Descriptor!.Kind == EngineSettingKind.Choice ? ValueText(l) : LeverName(l).ToLowerInvariant() + " " + ValueText(l)).ToList();
                details.AddRange(SummaryFacts(e, normal));
                string item = details.Count == 0 || !Chatty ? name : name + ", " + string.Join(", ", details);
                // An engine is chosen but not running (#1103): never read its
                // settings as if it were working. With PC audio off nothing reaches
                // the computer's engines at all, so it waits for PC audio, whether
                // or not it ran before (placeholder for Codex). Otherwise it is "not
                // running yet" unless it processed the last receive buffer: it
                // cannot run here, it is still building or warming, it failed to
                // start, no receive audio has arrived yet, Captured noise has no
                // profile, a noise profile is being captured, or the engine is
                // passing audio through because it became unavailable. Judged on
                // what the slot processed, never on the bank it holds: the slot
                // keeps a bank's id through every one of those gates (repair round
                // 1, Codex: Captured noise with no profile read as working).
                if (_radio() is { PcAudioOn: false })
                    item = L("audio.noise_surface.active.waiting_pc_audio", ("engine", name));
                // Its hardware is away and another engine runs in its place (#768).
                else if (slot.StandInEngineId is { Length: > 0 } other && slot.ProcessingEngineId == other)
                    item = L("audio.noise_surface.active.stand_in", ("engine", name), ("other", NameOf(other)));
                else if (slot.ProcessingEngineId != e.Id)
                    item = L("audio.noise_surface.active.waiting", ("engine", name));
                pcItems.Add(item);
            }
            if (radioItems.Count == 0 && pcItems.Count == 0) return L("audio.noise_surface.active.none");
            var parts = new List<string>();
            if (radioItems.Count > 0) parts.Add(L("audio.noise_surface.active.radio", ("list", string.Join("; ", radioItems))));
            if (pcItems.Count > 0) parts.Add(L("audio.noise_surface.active.computer", ("list", string.Join("; ", pcItems))));
            return string.Join(" ", parts);
        }

        public void SpeakActive() => Say(ActiveSummary(), SpeechSubject.NoiseActiveSummary);

        /// <summary>
        /// An engine's name with its state, as a list's row says it (#158,
        /// #1552): a radio engine is on or off; a computer engine is one of a
        /// group, so it is selected or unselected, or the summary's own words
        /// when it is chosen and not running yet. A choice kept in a group that
        /// is off is not selected. Null for a radio engine on transmit, which
        /// has none.
        /// </summary>
        public string? EngineRowText(string id, DenoiseDirection direction)
        {
            var e = _catalog.Find(id);
            if (e == null) return null;
            string name = Lexicon.Get(e.LabelKey);
            if (e.Factory == null && e.Side != DenoiseSide.Radio) return L("audio.noise_help.row.unavailable", ("engine", name)).TrimEnd('.');
            if (!e.Serves(direction)) return null;
            bool transmit = direction == DenoiseDirection.Transmit;
            if (e.Side == DenoiseSide.Radio) return ValueSubLayer.OnOffName(name, IsOn(id));
            bool selected = transmit ? TransmitIsOn(id) : IsOn(id);
            // This computer cannot run it: that it is unavailable, chosen or not, and why (#768).
            if (NotOnThisComputer(e))
                return Marked(selected ? L("audio.noise_surface.tx.active.cannot_run", ("engine", name))
                    : L("leader.help.list.name_state", ("name", name), ("state", Lexicon.Get("audio.noise_availability.unavailable"))),
                    Lexicon.Get(DenoiseEngineCatalog.UnavailabilityKey(SafeAvailability(e))));
            if (selected)
            {
                var running = transmit ? _txChain()?.SlotOf(e.Family!.Value) : SlotFor(e);
                if (!transmit && _radio() is { PcAudioOn: false }) return L("audio.noise_surface.active.waiting_pc_audio", ("engine", name)).TrimEnd('.');
                if (running?.StandInEngineId is { Length: > 0 } other && running.ProcessingEngineId == other)
                    return L("audio.noise_surface.active.stand_in", ("engine", name), ("other", NameOf(other))).TrimEnd('.');
                if (transmit && TransmitAvailability(e) != Unavailability.None) return L("audio.noise_surface.tx.active.cannot_run", ("engine", name));
                if (running != null && running.ProcessingEngineId != id) return L("audio.noise_surface.active.waiting", ("engine", name));
            }
            return L("leader.help.list.name_state", ("name", name),
                ("state", L(selected ? "audio.noise_help.row.selected" : "audio.noise_help.row.unselected")));
        }

        /// <summary>
        /// The two facts the summary's main levers leave out (Track E follow-up
        /// E1, ruled S11, "fold em"; heard on the Track S walk): the model, when
        /// the engine has one and it is not already among the main levers
        /// (RNNoise's is Advanced; NNR's is main and already named), and the
        /// noise floor, which every computer engine has. Said with the other
        /// details, so at Chatty only. The words are placeholders for Codex;
        /// note that Captured noise's own "floor" setting is named beside this
        /// one, the clash the Track S walk heard.
        /// </summary>
        private IEnumerable<string> SummaryFacts(DenoiseEngineEntry e, IReadOnlyList<NoiseLever> normal)
        {
            if (normal.All(l => l.Key != "model")
                && Levers(e.Id, includeAdvanced: true).FirstOrDefault(l => l.Key == "model" && l.Kind == NoiseLeverKind.Setting) is { } model)
                yield return L("audio.noise_surface.active.model", ("model", ValueText(model)));
            if (FloorLeverOf(e.Id) is { } floor && NumberOf(floor) != null)
                yield return L("audio.noise_surface.active.floor", ("value", ValueText(floor)));
        }

        // ────────────────────────────────────────────────────────────────
        //  Feature Availability (E12)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// The "Computer noise reduction" group the Feature Availability
        /// window appends after the radio's rows: a heading line, then one line
        /// per computer engine from the catalog's probe, in the window's
        /// "Feature: status - reason" form, with the action where there is one.
        /// The probes start nothing.
        /// </summary>
        public IReadOnlyList<string> ComputerAvailabilityLines()
        {
            var lines = new List<string> { Lexicon.Get("audio.noise_availability.heading") };
            foreach (var e in Engines(DenoiseGroup.NoiseReduction).Where(e => e.Side == DenoiseSide.Pc))
            {
                string name = Lexicon.Get(e.LabelKey);
                if (e.Factory == null)
                {
                    lines.Add(Lexicon.Get("audio.noise_availability.line", ("engine", name), ("status", Lexicon.Get("audio.noise_availability.unavailable")),
                        ("reason", Lexicon.Get("audio.noise_availability.reason.notinversion"))));
                    continue;
                }
                var reason = SafeAvailability(e);
                if (reason == Unavailability.None)
                    lines.Add(Lexicon.Get("audio.noise_availability.available_line", ("engine", name), ("status", Lexicon.Get("audio.noise_availability.available"))));
                else
                    lines.Add(Lexicon.Get("audio.noise_availability.line", ("engine", name), ("status", Lexicon.Get("audio.noise_availability.unavailable")),
                        ("reason", Lexicon.Get(AvailabilityReasonKey(reason)))));
                lines.AddRange(ModelAvailabilityLines(e, name));
            }
            return lines;
        }

        /// <summary>
        /// One line for each model of an engine that cannot run here, with its
        /// reason (#1019: an RNNoise model whose library is missing). Models that
        /// can run add nothing, so a healthy install reads exactly as before.
        /// </summary>
        private IEnumerable<string> ModelAvailabilityLines(DenoiseEngineEntry e, string engineName)
        {
            if (e.Settings.FirstOrDefault(d => d.Name == "model") is not { Options: { } options }) yield break;
            foreach (var option in options)
            {
                if (option.Probe is not { } probe) continue;
                var reason = SafeProbe(probe, e.Id + "." + option.Name);
                if (reason == Unavailability.None) continue;
                yield return Lexicon.Get("audio.noise_availability.model_line", ("engine", engineName), ("model", Lexicon.Get(option.LabelKey)),
                    ("status", Lexicon.Get("audio.noise_availability.unavailable")), ("reason", Lexicon.Get(AvailabilityReasonKey(reason))));
            }
        }
    }
}
