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
        //  Favourites (ruled 2026-10-18 17:19, D4, and 2026-11-07 21:12-21:16)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Where the favourites are kept for every radio (Sprint 49 words, night question S2, Noel 2026-12-13: the
        /// favourites are shared, the same for every radio): the one writer, which applies the change from the first
        /// list to the second onto the list in the settings root's audioConfig.xml
        /// (<see cref="AudioOutputConfig.WriteNoiseFavourites"/>) and returns the list now there, or null when it
        /// could not write. Called after every change to the list, from Home, the menu, the layer or Escape's
        /// put-back, with or without a radio, because the controller's own save (the whole config) runs only while
        /// the receive pipeline is up, and never writes the list. Null in a test that does not need it.
        /// </summary>
        public Func<IReadOnlyList<NoiseFavourite>, IReadOnlyList<NoiseFavourite>, IReadOnlyList<NoiseFavourite>?>? PersistFavourites { get; set; }

        /// <summary>
        /// The list changed from <paramref name="before"/> to what the config holds now: write that change where
        /// every radio reads it, and take the list that results, which also holds any change another running
        /// instance made since this one last read it (the words repair, Codex's blocker 1). A change the open
        /// layer made is also noted on its picture, so its Escape takes back that and nothing else.
        /// </summary>
        private void SaveFavourites(List<NoiseFavourite> before, string source)
        {
            if (_config() is not { } config) return;
            var after = AudioOutputConfig.CopyNoiseFavourites(config.NoiseFavourites);
            if (source == LayerSource && _live is { } snap)
                snap.LayerFavourites = NoiseFavouritesMerge.Merge(before, after, snap.LayerFavourites ?? snap.Favourites);
            if (PersistFavourites?.Invoke(before, after) is { } onDisk && !NoiseFavouritesMerge.Same(onDisk, config.NoiseFavourites))
                config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(onDisk);
        }

        /// <summary>A copy of the list as it stands, for <see cref="SaveFavourites"/> to compare against.</summary>
        private List<NoiseFavourite> FavouritesNow() => AudioOutputConfig.CopyNoiseFavourites(_config()?.NoiseFavourites);

        /// <summary>The favourites in bracket order. Empty when none is marked.</summary>
        public IReadOnlyList<NoiseFavourite> Favourites => _config()?.NoiseFavourites ?? new List<NoiseFavourite>();

        /// <summary>A favourite's spoken name: the operator's own, else the engine's name and its model's ("NNR Premium CW").</summary>
        public string FavouriteName(NoiseFavourite f) =>
            f.Name.Length > 0 ? f.Name : f.Model is { Length: > 0 } m && !QuietModel(f.EngineId, m) ? NameOf(f.EngineId) + " " + ModelName(m) : NameOf(f.EngineId);

        /// <summary>
        /// Whether a favourite's model goes unsaid: the DEFAULT model of an engine
        /// whose model is an Advanced setting (RNNoise, #1019). An operator who never
        /// opened Advanced hears "RNNoise", as before the model existed; a
        /// favourite on another model is named with it. NNR's model is a main
        /// lever, so NNR favourites are always named with their model, as before.
        /// </summary>
        private bool QuietModel(string engineId, string model) =>
            _catalog.Find(engineId)?.Settings.FirstOrDefault(d => d.Name == "model") is { Advanced: true } d && d.Default.Choice == model;

        /// <summary>The model an engine is set to now, for a favourite to carry; null for an engine with no model.</summary>
        public string? CurrentModel(string id)
        {
            var e = _catalog.Find(id);
            if (e == null || !e.Settings.Any(d => d.Name == "model")) return null;
            if (SlotFor(e) is { } slot) return slot.GetSetting(id, "model").Choice;
            return e.Settings.First(d => d.Name == "model").Default.Choice;
        }

        /// <summary>Whether an engine (in its current model) is a favourite.</summary>
        public bool IsFavourite(string id) => Favourites.Any(f => f.SameAs(id, CurrentModel(id)));

        /// <summary>
        /// Add the engine, in the model it is set to now, to the end of the
        /// favourites, or take it out if it is already there. Says which.
        /// </summary>
        public void ToggleFavourite(string id, string source) => ToggleFavourite(id, source, DenoiseDirection.Receive);

        /// <summary>
        /// As <see cref="ToggleFavourite(string, string)"/>, the engine in the model
        /// its slot in <paramref name="direction"/> holds (Track H2: one list, and
        /// the layer's favourite key after T marks the transmit engine as it is set).
        /// </summary>
        public void ToggleFavourite(string id, string source, DenoiseDirection direction)
        {
            var config = _config();
            if (config == null || _catalog.Find(id) == null) return;
            Current = id;
            string? model = CurrentModel(id, direction);
            var before = FavouritesNow();
            var existing = config.NoiseFavourites.FirstOrDefault(f => f.SameAs(id, model));
            var entry = existing ?? new NoiseFavourite { EngineId = id, Model = model };
            string name = FavouriteName(entry);
            if (existing != null) config.NoiseFavourites.Remove(existing);
            else config.NoiseFavourites.Add(entry);
            SaveFavourites(before, source);
            // The favourites are the shared delay's set (#873).
            PublishSharedDelays();
            NoiseSettingsJournal.Record(NoiseJournalKind.Favourite, source, id, model ?? "", existing != null ? "favourite" : "", existing != null ? "" : "favourite");
            _persist();
            Say(L(existing != null ? "audio.noise_surface.favourite_removed" : "audio.noise_surface.favourite_added", ("name", name)), SpeechSubject.NoiseFavourite);
        }

        /// <summary>Set a favourite on or off outright (Home's Favourite checkbox, Settings' checklist).</summary>
        public void SetFavourite(string id, bool favourite, string source)
        {
            if (IsFavourite(id) != favourite) ToggleFavourite(id, source);
        }

        /// <summary>Move a favourite to a position (1-based, clamped): Settings' typed position field and its Move up and Move down.</summary>
        public void MoveFavourite(int from, int toPosition)
        {
            var config = _config();
            if (config == null || from < 0 || from >= config.NoiseFavourites.Count) return;
            var before = FavouritesNow();
            var item = config.NoiseFavourites[from];
            config.NoiseFavourites.RemoveAt(from);
            int to = Math.Clamp(toPosition - 1, 0, config.NoiseFavourites.Count);
            config.NoiseFavourites.Insert(to, item);
            SaveFavourites(before, "");
            _persist();
        }

        /// <summary>Rename a favourite (optional; empty puts back the engine-and-model name).</summary>
        public void RenameFavourite(int index, string name)
        {
            var config = _config();
            if (config == null || index < 0 || index >= config.NoiseFavourites.Count) return;
            var before = FavouritesNow();
            config.NoiseFavourites[index].Name = (name ?? "").Trim();
            SaveFavourites(before, "");
            _persist();
        }

        // ── The bracket keys ──

        private int _stepIndex = -1;
        private bool _toldNoFavourites;

        /// <summary>Start a fresh layer session: the step position and the once-per-session sentence reset.</summary>
        public void BeginSession()
        {
            _stepIndex = -1;
            _txStepIndex = -1;
            _toldNoFavourites = false;
            Current = null;
            CurrentLeverIndex = 0;
            // Every layer session opens on receive; T turns it (Track H2). A cursor
            // assignment from work scheduled before now is stale, and neither
            // direction's 0-key list outlives the session it was made in
            // (repair round 1, items 2 and 3).
            LayerDirection = DenoiseDirection.Receive;
            _cursorEpoch++;
            ForgetZero();
        }

        /// <summary>The list the brackets walk: the favourites, or every engine when none is marked.</summary>
        public IReadOnlyList<NoiseFavourite> StepList() =>
            Favourites.Count > 0 ? Favourites.ToList()
                : Engines().Select(e => new NoiseFavourite { EngineId = e.Id }).ToList();

        /// <summary>
        /// ] and [: turn the next (or previous) favourite on. The engine
        /// stepped FROM turns off only when both are in the same subject
        /// (Noel 2026-11-07 21:12-21:15): reducer to reducer, or blanker or
        /// notch to blanker or notch; between the two subjects nothing turns
        /// off. Two favourites of ONE engine change its model in place, never
        /// turning it off. An unavailable favourite says why, and the next
        /// press moves on.
        /// </summary>
        public void Step(int direction, string source)
        {
            // The once-per-session "no favourites" sentence and the step's own
            // answer are one utterance, so the answer cannot cut it (#1110).
            using var oneUtterance = OneUtterance();
            using var ownedRx = OwnRx(source); // the layer's own receive change, for its Escape (#1150)
            var list = StepList();
            if (list.Count == 0) return;
            if (Favourites.Count == 0 && !_toldNoFavourites)
            {
                _toldNoFavourites = true;
                Say(Lexicon.Get("audio.noise_surface.no_favourites", VerbosityLevel.Chatty), SpeechSubject.NoiseFavourite, VerbosityLevel.Chatty);
            }
            if (_stepIndex < 0 || _stepIndex >= list.Count)
                _stepIndex = Current == null ? -1 : list.ToList().FindIndex(f => f.EngineId == Current);
            NoiseFavourite? from = _stepIndex >= 0 && _stepIndex < list.Count ? list[_stepIndex] : null;
            int next = _stepIndex < 0 ? (direction > 0 ? 0 : list.Count - 1) : ((_stepIndex + Math.Sign(direction)) % list.Count + list.Count) % list.Count;
            _stepIndex = next;
            var to = list[next];
            var e = _catalog.Find(to.EngineId);
            if (e == null) return;
            Current = e.Id; CurrentLeverIndex = 0;

            // Judged on the model the favourite lands on, not the one chosen now, so a
            // favourite on a healthy model recovers from a missing one, and one on a
            // missing model says why rather than switching to it.
            if (!CanRun(e, out Action speakWhy, to.Model)) { speakWhy(); return; }

            if (from != null && from.EngineId == to.EngineId)
            {
                // The same engine in another model: changed in place, under
                // the mode's rule (B4), so a voice model in CW lands on CW's.
                if (to.Model != null && e.Side == DenoiseSide.Pc && SlotFor(e) is { } slot)
                {
                    SetModelQuietly(e, slot, to.Model, source);
                    if (!IsOn(e.Id)) TurnComputerOn(e, source, speak: false, model: to.Model);
                }
                else if (!IsOn(e.Id)) TurnOn(e, to.Model, source);
                string inPlace = L("audio.noise_surface.on", ("engine", SteppedName(to))) + CwModelClause(to);
                // A computer engine changing model in place is a receive switch (#873).
                if (e.Side == DenoiseSide.Pc) SayEngineSwitch(inPlace);
                else Say(inPlace, SpeechSubject.NoiseEngineSwitch);
                return;
            }

            var fromEntry = from == null ? null : _catalog.Find(from.EngineId);
            bool turnOffFrom = fromEntry != null && fromEntry.Group == e.Group && IsOn(fromEntry.Id);
            string? replaced = TurnOn(e, to.Model, source);
            if (turnOffFrom && fromEntry!.Id != replaced) TurnOff(fromEntry, source);
            string? offName = turnOffFrom ? FavouriteName(from!) : replaced != null ? NameOf(replaced) : null;
            string stepped = (offName == null ? L("audio.noise_surface.on", ("engine", SteppedName(to)))
                                 : L("audio.noise_surface.on_replacing", ("engine", SteppedName(to)), ("other", offName))) + CwModelClause(to);
            // A receive computer engine replacing another computer engine is a switch (#873).
            if (e.Side == DenoiseSide.Pc && fromEntry?.Side == DenoiseSide.Pc && offName != null) SayEngineSwitch(stepped);
            else Say(stepped, SpeechSubject.NoiseEngineSwitch);
        }

        /// <summary>Whether a favourite's model was not the one it landed on (in CW, a voice model lands on CW's, B4).</summary>
        private bool LandedElsewhere(NoiseFavourite f) =>
            f.Model is { Length: > 0 } wanted && CurrentModel(f.EngineId) is string landed && landed != wanted;

        /// <summary>The name a stepped-to favourite is spoken by: the model it actually landed on, when the mode's rule chose another.</summary>
        private string SteppedName(NoiseFavourite f) =>
            LandedElsewhere(f) ? NameOf(f.EngineId) + " " + ModelName(CurrentModel(f.EngineId)!) : FavouriteName(f);

        /// <summary>At Chatty, why the model differs from the favourite's (the CW rule), said after the switch.</summary>
        private string CwModelClause(NoiseFavourite f) =>
            LandedElsewhere(f) && Chatty ? " " + L("audio.noise_surface.cw_model", ("model", ModelName(CurrentModel(f.EngineId)!))) : "";

        /// <summary>Turn an engine on without speaking; returns the computer engine it replaced in its slot, if any.</summary>
        private string? TurnOn(DenoiseEngineEntry e, string? model, string source)
        {
            if (e.Side == DenoiseSide.Radio)
            {
                if (_radio() is { } r && !IsOn(e.Id)) WriteRadioSwitch(e, r, true, source, byApp: false);
                return null;
            }
            if (IsOn(e.Id)) { if (model != null && SlotFor(e) is { } s) SetModelQuietly(e, s, model, source); return null; }
            return TurnComputerOn(e, source, speak: false, model: model);
        }

        private void TurnOff(DenoiseEngineEntry e, string source)
        {
            if (e.Side == DenoiseSide.Radio) { if (_radio() is { } r) WriteRadioSwitch(e, r, false, source, byApp: false); return; }
            TurnComputerOff(e, source, speak: false);
        }

        /// <summary>Whether stepping onto an engine can turn it on here; when not, the action that says why (Terse form).</summary>
        private bool CanRun(DenoiseEngineEntry e, out Action speakWhy, string? model = null)
        {
            speakWhy = () => { };
            if (e.Side == DenoiseSide.Radio)
            {
                var r = _radio();
                if (r == null) { speakWhy = NoRadio; return false; }
                if (RadioRefusal(e, r, out _) != null) { speakWhy = () => RefuseRadio(e, r); return false; }
                return true;
            }
            if (SlotFor(e) == null) { speakWhy = NoRadio; return false; }
            if (e.Factory == null)
            {
                speakWhy = () => Say(L("audio.noise_surface.not_in_version", ("engine", Lexicon.Get(e.LabelKey))), SpeechSubject.NoiseUnavailable);
                return false;
            }
            var reason = SafeAvailability(e, model);
            if (reason is Unavailability.None or Unavailability.HelperNotRunning) return true; // not running yet: choosing it starts it
            speakWhy = () => SpeakUnavailable(e, reason, kept: false);
            return false;
        }
    }
}
