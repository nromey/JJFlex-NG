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
        /// the receive pipeline is up, and never writes the list. Returns the list on disk before and after the
        /// write (<see cref="NoiseFavouritesWrite"/>). Null in a test that does not need it: the config is then
        /// the only copy, and a change to it is the whole of what changed.
        /// </summary>
        public Func<IReadOnlyList<NoiseFavourite>, IReadOnlyList<NoiseFavourite>, NoiseFavouritesWrite?>? PersistFavourites { get; set; }

        /// <summary>
        /// The list changed from <paramref name="before"/> to what the config holds now: write that change where
        /// every radio reads it, and take the list that results, which also holds any change another running
        /// instance made since this one last read it (the words repair, Codex's blocker 1). What the write really
        /// changed on disk is noted on the open layer's picture (repair round two): the layer's own, so its Escape
        /// takes back that and nothing else; anyone else's, so the layer stops owning what it touched.
        /// </summary>
        private void SaveFavourites(List<NoiseFavourite> before, string source)
        {
            if (_config() is not { } config) return;
            var after = AudioOutputConfig.CopyNoiseFavourites(config.NoiseFavourites);
            // A change whose write failed is still in this copy and not on disk (repair round three, the failed-write
            // class): while this copy still holds it, the next change is measured from the list before it, so it is
            // tried again and never becomes the baseline. Measured from the copy, it was dropped from the disk
            // without a word, and taking it back out deleted another instance's later add of the same favourite.
            if (_unsavedFavourites is { } unsaved && ReferenceEquals(unsaved.Config, config)
                && ReferenceEquals(unsaved.List, config.NoiseFavourites) && NoiseFavouritesMerge.Same(before, unsaved.After))
                before = unsaved.Before;
            _unsavedFavourites = null;
            var write = PersistFavourites == null ? new NoiseFavouritesWrite(before, after) : PersistFavourites(before, after);
            // A write that failed changed nothing on disk, so nothing is noted; the change stays in this copy, as before,
            // and waits to be tried again with the next change.
            if (write == null) { _unsavedFavourites = (config, config.NoiseFavourites, before, after); return; }
            if (!NoiseFavouritesMerge.Same(write.After, config.NoiseFavourites))
                config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(write.After);
            NoteFavouritesWrite(write, layer: source == LayerSource);
        }

        /// <summary>
        /// A change to the favourites this copy holds whose write failed (<see cref="SaveFavourites"/>): the config and
        /// the list object it is in, and the lists before and after it. Forgotten when the copy's list is replaced or
        /// the controller reads the disk, since the copy then holds what is on disk.
        /// </summary>
        private (AudioOutputConfig Config, List<NoiseFavourite> List, List<NoiseFavourite> Before, List<NoiseFavourite> After)? _unsavedFavourites;

        /// <summary>
        /// A write of the shared favourites this controller did not make, by another route of this instance
        /// (Settings' Apply, <see cref="AudioOutputConfig.CommitSettingsFavourites"/>): an open layer stops owning
        /// any favourite it changed (repair round two).
        /// </summary>
        public void NoteFavouritesWrittenElsewhere(NoiseFavouritesWrite write) => NoteFavouritesWrite(write, layer: false);

        /// <summary>
        /// Note one write on the open layer's picture (<see cref="NoiseSnapshot.LayerFavourites"/> and
        /// <see cref="NoiseSnapshot.LayerFavouriteWrites"/>), from what the write found and left on disk. First,
        /// what the list held before it is a look at the disk: a favourite the layer owns that no longer stands as
        /// the layer left it was changed by someone else since, so it is no longer the layer's. Then every favourite
        /// the write changed: anyone else's write that added, took out or renamed it ends the layer's claim on it;
        /// the layer's own write makes it the layer's, and is kept, to be undone at Escape. A favourite the layer's
        /// write puts back exactly as it was, among the same neighbours in the same order, is the layer's no more
        /// (repair round three: the same favourite and name in another place is still a change, Codex's second
        /// recheck).
        /// </summary>
        private void NoteFavouritesWrite(NoiseFavouritesWrite write, bool layer)
        {
            if (_live is not { } snap) return;
            ForgetOverwrittenFavourites(snap, write.Before);
            var owned = new HashSet<(string Engine, string Model)>();
            var afterKeys = KeysOf(write.After);
            foreach (var key in ChangedFavourites(write.Before, write.After))
            {
                var was = NoiseFavouritesMerge.Find(write.Before, key);
                var now = NoiseFavouritesMerge.Find(write.After, key);
                if (!layer)
                {
                    // Another route's add, removal or rename ends the claim. A move alone does not (as before this
                    // round: whether another writer's move of the layer's favourite is the layer's to undo is
                    // Noel's call, on #736).
                    if (!SameFavouriteState(was, now)) EndLayerClaim(snap, key);
                    continue;
                }
                if (snap.LayerFavourites.TryGetValue(key, out var claim))
                {
                    if (SameFavouriteState(claim.Was, now) && (claim.Was == null || SamePlace(claim.WasAmong, afterKeys, key)))
                    {
                        EndLayerClaim(snap, key);   // back as it was, where it was: nothing to take back
                        continue;
                    }
                    snap.LayerFavourites[key] = claim with { Left = CopyFavourite(now) };
                }
                else
                {
                    snap.LayerFavourites[key] = new LayerFavouriteChange(CopyFavourite(was), KeysOf(write.Before), CopyFavourite(now));
                }
                owned.Add(key);
            }
            if (owned.Count > 0)
                snap.LayerFavouriteWrites.Add(new LayerFavouriteWrite(
                    AudioOutputConfig.CopyNoiseFavourites(write.Before), AudioOutputConfig.CopyNoiseFavourites(write.After), owned));
        }

        /// <summary>The layer stops owning a favourite: it is out of the claims and out of every write Escape would undo.</summary>
        private static void EndLayerClaim(NoiseSnapshot snap, (string Engine, string Model) key)
        {
            snap.LayerFavourites.Remove(key);
            foreach (var w in snap.LayerFavouriteWrites) w.Owned.Remove(key);
        }

        /// <summary>
        /// Drop every favourite the layer owns that the list on disk no longer holds as the layer left it: another
        /// writer changed it, and the layer does not take back what it did not do. (A favourite another instance
        /// took out and put back exactly as it was cannot be told apart from one nobody touched; nothing on disk
        /// records who wrote an entry.)
        /// </summary>
        private static void ForgetOverwrittenFavourites(NoiseSnapshot snap, IReadOnlyList<NoiseFavourite> onDisk)
        {
            foreach (var key in snap.LayerFavourites.Keys.ToList())
                if (!SameFavouriteState(snap.LayerFavourites[key].Left, NoiseFavouritesMerge.Find(onDisk, key)))
                    EndLayerClaim(snap, key);
        }

        /// <summary>Whether a favourite stands the same in two readings: absent from both, or present in both with the same name.</summary>
        private static bool SameFavouriteState(NoiseFavourite? a, NoiseFavourite? b) =>
            a == null ? b == null : b != null && (a.Name ?? "") == (b.Name ?? "");

        private static NoiseFavourite? CopyFavourite(NoiseFavourite? f) =>
            f == null ? null : new NoiseFavourite { EngineId = f.EngineId, Model = f.Model, Name = f.Name };

        /// <summary>A list's favourites by engine and model, in order.</summary>
        private static List<(string Engine, string Model)> KeysOf(IEnumerable<NoiseFavourite> list) =>
            list.Where(f => f != null).Select(NoiseFavouritesMerge.Key).ToList();

        /// <summary>
        /// Whether <paramref name="key"/> stands in the same place in two lists: the same favourites, of those both
        /// lists hold, come before it. True when either list lacks it.
        /// </summary>
        private static bool SamePlace(IReadOnlyList<(string Engine, string Model)> a, IReadOnlyList<(string Engine, string Model)> b,
                                      (string Engine, string Model) key)
        {
            if (!a.Contains(key) || !b.Contains(key)) return true;
            var both = new HashSet<(string, string)>(a.Intersect(b));
            var aheadInA = new HashSet<(string, string)>(a.TakeWhile(k => k != key).Where(both.Contains));
            return aheadInA.SetEquals(b.TakeWhile(k => k != key).Where(both.Contains));
        }

        /// <summary>
        /// The favourites a write changed: added, taken out, renamed, or moved among the favourites it kept (repair
        /// round three: the place is part of what a write changes).
        /// </summary>
        private static List<(string Engine, string Model)> ChangedFavourites(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after)
        {
            var beforeKeys = KeysOf(before);
            var afterKeys = KeysOf(after);
            return beforeKeys.Concat(afterKeys).Distinct()
                .Where(k => !SameFavouriteState(NoiseFavouritesMerge.Find(before, k), NoiseFavouritesMerge.Find(after, k))
                            || !SamePlace(beforeKeys, afterKeys, k))
                .ToList();
        }

        /// <summary>
        /// The list as it stands where every instance reads it, through the one writer with nothing to change, which
        /// writes nothing; this config's own copy when no store is wired (a test) or the file cannot be read.
        /// </summary>
        private List<NoiseFavourite> FavouritesOnDisk(AudioOutputConfig config)
        {
            var read = PersistFavourites?.Invoke(Array.Empty<NoiseFavourite>(), Array.Empty<NoiseFavourite>());
            if (read == null) return AudioOutputConfig.CopyNoiseFavourites(config.NoiseFavourites);
            // Every caller makes the copy the list on disk (the layer's entry, Escape), so a change that failed to
            // save is either there by now or gone from the copy too: nothing is left to try again.
            _unsavedFavourites = null;
            return AudioOutputConfig.CopyNoiseFavourites(read.After);
        }

        /// <summary>
        /// Escape's put-back of the favourites: exactly what the layer still owns, onto the list on disk as it stands
        /// now, through the one writer (repair round two). The layer's own writes are undone last first, each from
        /// the lists on disk its write found and left and only for the favourites it still owns, so whatever order
        /// the layer's edits came in, its favourites go back in the order and the places it found them (repair round
        /// three, Codex's second recheck: two removals that each had the same next favourite came back swapped, and
        /// a favourite taken out and added again kept its new place). A favourite someone else changed since the
        /// layer did is left as it is, and so is everything else another writer did. Returns the write, or null when
        /// nothing was owned or the write failed; <paramref name="standing"/> is the list on disk afterwards, read
        /// even when the layer owns nothing.
        /// </summary>
        private NoiseFavouritesWrite? PutBackLayerFavourites(NoiseSnapshot snap, AudioOutputConfig config, out List<NoiseFavourite> standing)
        {
            // Read whether or not the layer owns anything: the closing sentence is chosen from the list that
            // stands after the put-back, and another instance may have changed it (repair round two, Step 2).
            var start = FavouritesOnDisk(config);
            standing = start;
            if (snap.LayerFavourites.Count == 0) { snap.LayerFavouriteWrites.Clear(); return null; }
            ForgetOverwrittenFavourites(snap, start);
            var target = AudioOutputConfig.CopyNoiseFavourites(start);
            for (int i = snap.LayerFavouriteWrites.Count - 1; i >= 0; i--)
            {
                var w = snap.LayerFavouriteWrites[i];
                if (w.Owned.Count == 0) continue;
                var (from, to) = OwnedPartOf(w);
                target = NoiseFavouritesMerge.Merge(from, to, target);   // this write, the other way round
            }
            snap.LayerFavourites.Clear();
            snap.LayerFavouriteWrites.Clear();
            if (NoiseFavouritesMerge.Same(start, target)) return null;
            var write = PersistFavourites == null ? new NoiseFavouritesWrite(start, target) : PersistFavourites(start, target);
            if (write != null) standing = AudioOutputConfig.CopyNoiseFavourites(write.After);
            return write;
        }

        /// <summary>
        /// One of the layer's writes as the change to undo: from the list it left back to the list it found, with
        /// every favourite it changed that the layer no longer owns left as the write left it (an add stays, a
        /// removal stays, a rename stays). The layer's only favourite action is the toggle, one favourite per write,
        /// so a write it no longer owns any of is skipped before this is asked, and none of its writes moves a
        /// favourite it kept; a layer key that reordered would need that move left out here too.
        /// </summary>
        private static (List<NoiseFavourite> From, List<NoiseFavourite> To) OwnedPartOf(LayerFavouriteWrite w)
        {
            var from = AudioOutputConfig.CopyNoiseFavourites(w.After);
            var to = AudioOutputConfig.CopyNoiseFavourites(w.Before);
            foreach (var key in ChangedFavourites(w.Before, w.After).Where(k => !w.Owned.Contains(k)))
            {
                var was = NoiseFavouritesMerge.Find(w.Before, key);
                var now = NoiseFavouritesMerge.Find(w.After, key);
                if (was == null) from.RemoveAll(f => NoiseFavouritesMerge.Key(f) == key);        // its add is not undone
                else if (now == null) to.RemoveAll(f => NoiseFavouritesMerge.Key(f) == key);     // its removal is not undone
                else NoiseFavouritesMerge.Find(to, key)!.Name = now.Name;                         // its rename is not undone
            }
            return (from, to);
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
