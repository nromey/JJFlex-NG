using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    // Defaults for one setting at a time (#1553; the operator's own ones #1608, Noel 2026-12-28).
    //
    // Backspace goes to the operator's own default for the setting the arrows are on when one is
    // saved, else to the built-in one; Shift and Backspace always goes to the built-in one; Ctrl and
    // Backspace saves the level last asked for as the operator's own, and pressed again on a level that
    // already is that default it clears it. The answer says which default it was. A radio engine and
    // the radio's equaliser have no built-in default anybody knows, which is why one of his own helps.
    //
    // Return to defaults (Shift+Alt+R and Home's button) stays the built-in ones: it neither uses
    // nor clears his. Escape leaves a saved default saved.
    public sealed partial class NoiseController
    {
        /// <summary>
        /// Writes one change to the operator's own defaults into the settings file every radio reads and into
        /// the settings in use; false when the file did not take it. A test keeps it in memory.
        /// </summary>
        internal Func<Action<AudioOutputConfig>, bool>? KeepOwnDefault { get; set; }

        private bool WriteOwnDefault(Action<AudioOutputConfig> change) =>
            KeepOwnDefault?.Invoke(change) ?? AudioOutputConfig.UpdateSaved(RadioConfig.AppDataRoot, change, _config());

        private EngineSettingValue? OwnDefault(NoiseSettingId id) => NoiseOwnDefault.Find(_config()?.NoiseOwnDefaults, id);

        private string OwnDefaultClause => L("audio.noise_surface.default_own");
        private string BuiltInDefaultClause => L("audio.noise_surface.default_built_in");

        /// <summary>Which default a setting goes to, and the clause that says so.</summary>
        private (EngineSettingValue Value, string Clause) DefaultOr(EngineSettingValue? own, bool builtIn, Func<EngineSettingValue> builtInValue) =>
            !builtIn && own is { } value ? (value, OwnDefaultClause) : (builtInValue(), BuiltInDefaultClause);

        /// <summary>
        /// Save a setting's level as the operator's own default; the same key on a level that already is that
        /// default clears it. Said either way.
        /// </summary>
        private void SaveOrClearOwnDefault(NoiseSettingId id, EngineSettingValue now, string what, string valueText, string subject)
        {
            bool clear = OwnDefault(id) is { } saved && Same(saved, now);
            bool kept = WriteOwnDefault(c => c.NoiseOwnDefaults = NoiseOwnDefault.With(c.NoiseOwnDefaults, id, clear ? null : now));
            Say(L(clear ? "audio.noise_surface.default_cleared" : "audio.noise_surface.default_saved", ("setting", what), ("value", valueText)), subject);
            if (!kept) AudioOutputConfig.SayChoiceNotSaved();
        }

        // ── What was asked for on transmit and waits for the unkey ──

        /// <summary>
        /// Settings heard as asked for that the getters do not read yet, because the change waits behind another
        /// one held for the unkey. Saving takes the value that was heard.
        /// </summary>
        private readonly ConcurrentDictionary<object, StrongBox<object>> _waiting = new();

        private T Heard<T>(object id, T now) => _waiting.TryGetValue(id, out var asked) ? (T)asked.Value! : now;

        /// <summary>
        /// Remember what was asked for until its change has run or was withdrawn: a record right behind it, with the
        /// same owner, forgets it then (<see cref="TxNoiseChain.AfterHeld"/>). Returns the timing it was given.
        /// </summary>
        private TxChangeResult NoteAsked(TxNoiseChain chain, object id, object value, TxChangeResult timing)
        {
            if (timing.Timing != TxChangeTiming.AtUnkey) return timing;
            var asked = new StrongBox<object>(value);
            _waiting[id] = asked;
            chain.AfterHeld(() => _waiting.TryRemove(new KeyValuePair<object, StrongBox<object>>(id, asked)));
            return timing;
        }

        private TxChangeResult AskSetting(TxNoiseChain chain, string engineId, string name, EngineSettingValue value) =>
            NoteAsked(chain, new NoiseSettingId(DenoiseDirection.Transmit, engineId, name), value, chain.SetSetting(engineId, name, value));

        // ── The level the arrows are on ──

        /// <summary>A lever's id. NNR's model and NR2's noise estimator have a built-in default of their own in CW, so an own one saved there is kept apart.</summary>
        private NoiseSettingId SettingId(NoiseLever lever) => new(lever.Direction, lever.EngineId,
            lever.Kind == NoiseLeverKind.RadioLevel ? "level" : lever.Key,
            Cw: lever.Direction == DenoiseDirection.Receive && CurrentGroup == NoiseModeGroup.Cw
                && (lever.EngineId, lever.Key) is ("nnr", "model") or ("nr2", "noise_estimator"));

        /// <summary>The operator's own default for a lever, as this version can set it: an option that is gone is no default.</summary>
        private EngineSettingValue? OwnDefault(NoiseLever lever)
        {
            if (OwnDefault(SettingId(lever)) is not { } own) return null;
            switch (lever.Kind)
            {
                case NoiseLeverKind.RadioLevel: return own;   // the write keeps it within the radio's range
                case NoiseLeverKind.Floor: return new EngineSettingValue(Math.Clamp(own.Number, NoiseFloor.Min, NoiseFloor.Max));
                case NoiseLeverKind.Setting:
                    var snapped = lever.Descriptor!.Snap(own);
                    return own.Choice == snapped.Choice ? snapped : null;
                default: return null;
            }
        }

        /// <summary>
        /// Backspace (#1553, ruled 2026-12-27), and with <paramref name="builtIn"/> Shift and Backspace: the
        /// level the arrows are on goes back to its default, and nothing else moves. A radio level has no known
        /// built-in default, so without one of the operator's own it says why and writes nothing, as
        /// <see cref="ReturnToDefaults"/> does.
        /// </summary>
        public void ReturnCurrentToDefault(string source, bool builtIn = false)
        {
            if (CurrentLever is not { } lever) { SayNoLever(); return; }
            var e = _catalog.Find(lever.EngineId)!;
            var own = builtIn ? null : OwnDefault(lever);
            if (own == null && lever.Kind == NoiseLeverKind.RadioLevel) { SayNoRadioDefault(NameOf(e.Id)); return; }
            Move(lever, source, _ => own ?? BuiltInDefault(lever, e, source), 0, own != null ? OwnDefaultClause : BuiltInDefaultClause);
        }

        private EngineSettingValue BuiltInDefault(NoiseLever lever, DenoiseEngineEntry e, string source) => lever.Kind switch
        {
            NoiseLeverKind.Floor => new EngineSettingValue(NoiseFloor.DefaultFloor(e.Id, lever.Direction)),
            NoiseLeverKind.ListenRemoved => new EngineSettingValue(0),
            _ when lever.Direction == DenoiseDirection.Transmit => lever.Descriptor!.Default,
            // As Return to defaults: in CW the model is the CW rule's pick.
            _ when e.Id == "nnr" && lever.Key == "model" && CurrentGroup == NoiseModeGroup.Cw => new EngineSettingValue(0, ChooseCwModel(source).Model),
            _ => DefaultFor(e, lever.Descriptor!),
        };

        /// <summary>Ctrl and Backspace: the level the arrows are on becomes the operator's own default, or stops being it.</summary>
        public void SaveCurrentAsDefault()
        {
            using var oneUtterance = OneUtterance();
            if (CurrentLever is not { } lever) { SayNoLever(); return; }
            var e = _catalog.Find(lever.EngineId)!;
            if (RefuseNotHere(e, lever.Direction)) return;
            bool transmit = lever.Direction == DenoiseDirection.Transmit;
            if (e.Side == DenoiseSide.Radio)
            {
                if (_radio() is not { } r) { NoRadio(); return; }
                if (RefuseRadio(e, r)) return;
                FollowActiveSlice();
            }
            else if (transmit ? _txChain() is null : SlotFor(e) == null) { NoRadio(); return; }

            string subject = transmit ? SpeechSubject.TransmitNoiseLevel : SpeechSubject.NoiseLevel;
            string name = NameOf(e.Id), setting = name + " " + LeverAfterEngine(name, LeverName(lever));
            // Never left on, so there is nothing to come back to.
            if (lever.Kind == NoiseLeverKind.ListenRemoved) { Say(L("audio.noise_surface.default_none_kept", ("setting", setting)), subject); return; }
            var id = SettingId(lever);
            var now = Heard(id, Raw(lever));
            SaveOrClearOwnDefault(id, now, setting, transmit ? HeldValueText(lever, now) : ValueText(lever), subject);
        }

        private void SayNoLever() =>
            Say(CurrentInLayerDirection is not string at ? L(NoEngineYetKey) : NoLeversSentence(at), LayerSubject(SpeechSubject.NoiseLevel));

        /// <summary>The radio reports no factory level, so there is none to return to (open fact 16); nothing is written.</summary>
        public void SayNoRadioDefault(string name) =>
            Say(L("audio.noise_surface.defaults_radio", ("engine", name)), SpeechSubject.NoiseDefaults);

        // ── The radio's equaliser: a default for each band, on each side ──

        private static NoiseSettingId RadioBandId(DenoiseDirection side, int band) =>
            new(side, "radio-equalizer", FlexBase.EqBandHz[band].ToString(CultureInfo.InvariantCulture));

        public void ReturnRadioEqualizerBandToDefault(DenoiseDirection side, int band, bool builtIn, string source)
        {
            using var oneUtterance = OneUtterance();
            band = Math.Clamp(band, 0, RadioEqualizerBands - 1);
            if (builtIn || OwnDefault(RadioBandId(side, band)) is not { } own) { SayNoRadioDefault(RadioEqualizerBandName(band)); return; }
            if (RadioEqOrSayWhy(side, out var r) is not { } before) return;
            PlaceRadioEqualizerBand(r!, side, before, band, (int)Math.Round(Math.Clamp(own.Number, FlexBase.EqLevelMin, FlexBase.EqLevelMax)), source, OwnDefaultClause);
        }

        public void SaveRadioEqualizerBandAsDefault(DenoiseDirection side, int band)
        {
            using var oneUtterance = OneUtterance();
            band = Math.Clamp(band, 0, RadioEqualizerBands - 1);
            if (RadioEqOrSayWhy(side, out _) is not { } eq) return;
            int level = FlexBase.GetEqBand(eq, band);
            SaveOrClearOwnDefault(RadioBandId(side, band), new EngineSettingValue(level), RadioEqualizerBandName(band), RadioBandLevelText(level), RadioEqSubject(side));
        }

        // ── Our equaliser: a default for each of a band's settings, whichever band ──

        private const string EqWaiting = "the transmit equaliser"; // its shape is written whole

        private static NoiseSettingId EqualizerFieldId(ParametricEqEditorModel eq) => new(eq.Side, "equalizer", eq.Current.ToString());

        public void ReturnEqualizerFieldToDefault(ParametricEqEditorModel eq, bool builtIn)
        {
            var own = OwnDefault(EqualizerFieldId(eq));
            if (eq.Current == ParametricEqEditorModel.Field.Kind && !ParametricEqKinds.All.Contains(own?.Choice ?? "")) own = null;
            var (value, clause) = DefaultOr(own, builtIn, () => ParametricEqEditorModel.AddedBandValue(eq.Current));
            SayInLayer(eq.PutField(value, clause), eq.Side);
        }

        public void SaveEqualizerFieldAsDefault(ParametricEqEditorModel eq)
        {
            using var oneUtterance = OneUtterance();
            if (eq.FieldNow(out string text, Heard<ParametricEqSetup?>(EqWaiting, null)) is not { } now) { Say(text, EqSubject(eq.Side)); return; }
            SaveOrClearOwnDefault(EqualizerFieldId(eq), now, ParametricEqEditorModel.FieldName(eq.Current), text, EqSubject(eq.Side));
        }

        // ── The de-esser, the compressor and the limiter ──

        private static NoiseSettingId SettingId(DeEsserLever lever) => new(DenoiseDirection.Transmit, "deesser", lever.Key);
        private static NoiseSettingId SettingId(DynamicsLever lever) => new(DenoiseDirection.Transmit, lever.Stage, lever.Key);

        /// <summary>Backspace on a de-esser setting (#1553): the operator's own default, or what a new setup has.</summary>
        public void ReturnDeEsserToDefault(DeEsserLever lever, string source, bool builtIn = false)
        {
            var (value, clause) = DefaultOr(OwnDefault(SettingId(lever)), builtIn, () => new EngineSettingValue(DeEsserNumber(lever, new TxDeEsserSetup())));
            PutDeEsser(lever, value.Number, source, clause);
        }

        public void SaveDeEsserAsDefault(DeEsserLever lever)
        {
            using var oneUtterance = OneUtterance();
            double now = Heard(SettingId(lever), new EngineSettingValue(DeEsserNumber(lever))).Number;
            SaveOrClearOwnDefault(SettingId(lever), new EngineSettingValue(now), DeEsserLeverName(lever), DeEsserValueText(lever, now), SpeechSubject.TransmitDeEsser);
        }

        /// <summary>Backspace on a compressor or limiter setting (#1553): the operator's own default, or what a new setup has.</summary>
        public void ReturnDynamicsToDefault(DynamicsLever lever, string source, bool builtIn = false)
        {
            var (value, clause) = DefaultOr(OwnDefault(SettingId(lever)), builtIn,
                () => new EngineSettingValue(TxDynamicsEditorModel.ValueOf(lever, new TxCompressorSetup(), new TxLimiterSetup())));
            PutDynamics(lever, value.Number, source, speak: true, clause);
        }

        public void SaveDynamicsAsDefault(DynamicsLever lever)
        {
            using var oneUtterance = OneUtterance();
            double now = DynamicsAsked(lever);
            SaveOrClearOwnDefault(SettingId(lever), new EngineSettingValue(now), DynamicsLeverName(lever), DynamicsValueText(lever, now), DynamicsSubject(lever.Stage));
        }
    }
}
