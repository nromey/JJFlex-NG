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
            // This change, and before it any whose write failed while this copy still holds them (repair round
            // three, the failed-write class: a failed change is tried again with the next one, and never becomes
            // the baseline). One that something else has since put on disk, or that Settings' Apply found there
            // and noted, is already in the list it is applied onto below, so trying it again changes nothing.
            var queue = new List<FavouriteRequest>();
            if (_unsavedFavourites is { } unsaved && ReferenceEquals(unsaved.Config, config) && ReferenceEquals(unsaved.List, config.NoiseFavourites))
                queue.AddRange(unsaved.Requests);
            queue.Add(new FavouriteRequest(before, AudioOutputConfig.CopyNoiseFavourites(config.NoiseFavourites), source));
            _unsavedFavourites = null;
            // The changes are applied, in order, onto the list last known to stand on disk, not onto this copy,
            // which can also hold Settings' unsaved draft (repair round four, Codex's third recheck: Home unchecking
            // a favourite it saw only in that draft deleted another copy's same favourite). Unknown, the first
            // change's own starting list. Their net result is one write, so a failed add that the next change takes
            // back out writes nothing, and another copy's same favourite stays. Each favourite is the layer's only
            // when the last change that asked for it was the layer's (repair round four, Codex's third recheck: one
            // retry gave Home's add to the layer, and the layer's to Home).
            var known = config.NoiseFavouritesKnownOnDisk;
            var start = known ?? queue[0].Before;
            var want = start;
            var layerAsked = new HashSet<(string Engine, string Model)>();
            foreach (var request in queue)
            {
                want = NoiseFavouritesMerge.Merge(request.Before, request.After, want);
                foreach (var key in ChangedFavourites(request.Before, request.After))
                    if (request.Source == LayerSource) layerAsked.Add(key); else layerAsked.Remove(key);
            }
            var write = PersistFavourites == null ? new NoiseFavouritesWrite(start, want) : PersistFavourites(start, want);
            if (write == null)
            {
                // Nothing reached the disk: every change stays in this copy, to be tried again with the next one.
                _unsavedFavourites = (config, config.NoiseFavourites, queue);
                return;
            }
            if (!NoiseFavouritesMerge.Same(write.After, config.NoiseFavourites))
                config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(write.After);
            config.NoteNoiseFavouritesOnDisk(write.After);
            NoteFavouritesWrite(write, layerAsked);

            // Every favourite whose last asked-for change was to be present is present on disk, whatever the disk did
            // in between (repair round five, Codex's fourth recheck). The net write cannot say so for a favourite the
            // list it starts from already holds: a removal that failed and the re-add after it read as a move, or as
            // nothing at all, so when another copy took the favourite out meanwhile, the write left it out although
            // the re-add was announced. The list last known on disk, the list the write found and every change in the
            // retry are three different things; this compares the last of them with what the write left, and puts
            // back what was lost by a second write, an add onto the first one's result. A removal needs no such step:
            // the net write takes out every favourite its starting list holds that the last change wanted gone, and
            // one that list lacks was only added in this copy and taken back out before it reached the disk, so
            // another copy's same favourite stays (round three's protection, kept). A favourite last asked to be gone
            // that another copy renamed is still taken out (removal wins; kept by Noel 2026-12-17, night question S2,
            // "keep, this is exceedingly rare anyway").
            var lost = AskedPresent(queue).Where(k => NoiseFavouritesMerge.Find(write.After, k) == null).ToHashSet();
            if (lost.Count == 0) return;
            var putBack = new List<FavouriteRequest>();
            var from = AudioOutputConfig.CopyNoiseFavourites(write.After);
            foreach (var f in want.Where(x => x != null && lost.Contains(NoiseFavouritesMerge.Key(x))))
            {
                var to = WithFavourite(from, want, NoiseFavouritesMerge.Key(f));
                putBack.Add(new FavouriteRequest(from, to, layerAsked.Contains(NoiseFavouritesMerge.Key(f)) ? LayerSource : source));
                from = to;
            }
            var again = PersistFavourites == null ? new NoiseFavouritesWrite(write.After, from) : PersistFavourites(write.After, from);
            if (again == null)
            {
                // The put-back did not reach the disk: this copy shows what was announced, the disk is still known as
                // the first write left it, and the put-back is tried again with the next change.
                config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(from);
                config.NoteNoiseFavouritesOnDisk(write.After);
                _unsavedFavourites = (config, config.NoiseFavourites, putBack);
                return;
            }
            if (!NoiseFavouritesMerge.Same(again.After, config.NoiseFavourites))
                config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(again.After);
            config.NoteNoiseFavouritesOnDisk(again.After);
            NoteFavouritesWrite(again, layerAsked);
        }

        /// <summary>
        /// The favourites whose last change in <paramref name="queue"/> that added or took them out left them present:
        /// a rename or a move alone asks nothing about whether a favourite is there.
        /// </summary>
        private static HashSet<(string Engine, string Model)> AskedPresent(IEnumerable<FavouriteRequest> queue)
        {
            var last = new Dictionary<(string Engine, string Model), bool>();
            foreach (var request in queue)
                foreach (var key in request.Before.Concat(request.After).Where(f => f != null).Select(NoiseFavouritesMerge.Key).Distinct())
                {
                    bool was = NoiseFavouritesMerge.Find(request.Before, key) != null, now = NoiseFavouritesMerge.Find(request.After, key) != null;
                    if (was != now) last[key] = now;
                }
            return last.Where(kv => kv.Value).Select(kv => kv.Key).ToHashSet();
        }

        /// <summary>
        /// <paramref name="list"/> with the favourite <paramref name="order"/> holds under <paramref name="key"/> added
        /// as the merge adds one: before the nearest favourite after it in <paramref name="order"/> that the list holds,
        /// else at the end. A new list of copies.
        /// </summary>
        private static List<NoiseFavourite> WithFavourite(IReadOnlyList<NoiseFavourite> list, IReadOnlyList<NoiseFavourite> order, (string Engine, string Model) key)
        {
            var result = AudioOutputConfig.CopyNoiseFavourites(list);
            int i = order.ToList().FindIndex(x => x != null && NoiseFavouritesMerge.Key(x) == key);
            int at = result.Count;
            for (int j = i + 1; j < order.Count; j++)
            {
                if (order[j] == null) continue;
                int k = result.FindIndex(x => NoiseFavouritesMerge.Key(x) == NoiseFavouritesMerge.Key(order[j]));
                if (k >= 0) { at = k; break; }
            }
            result.Insert(at, CopyFavourite(order[i])!);
            return result;
        }

        /// <summary>One change to the favourites a surface asked for: the list before and after it in this copy, and who asked.</summary>
        private sealed record FavouriteRequest(List<NoiseFavourite> Before, List<NoiseFavourite> After, string Source);

        /// <summary>
        /// The changes to the favourites this copy holds whose write failed (<see cref="SaveFavourites"/>), in order:
        /// the config and the list object they are in, and the changes. Forgotten when the copy's list is replaced
        /// or the controller reads the disk, since the copy then holds what is on disk.
        /// </summary>
        private (AudioOutputConfig Config, List<NoiseFavourite> List, List<FavouriteRequest> Requests)? _unsavedFavourites;

        /// <summary>
        /// A write of the shared favourites this controller did not make, by another route of this instance
        /// (Settings' Apply, <see cref="AudioOutputConfig.CommitSettingsFavourites"/>): an open layer stops owning
        /// any favourite it changed (repair round two).
        /// </summary>
        public void NoteFavouritesWrittenElsewhere(NoiseFavouritesWrite write) => NoteFavouritesWrite(write, NoLayerRequest);

        private static readonly IReadOnlySet<(string Engine, string Model)> NoLayerRequest = new HashSet<(string Engine, string Model)>();

        /// <summary>
        /// Note one write on the open layer's picture (<see cref="NoiseSnapshot.LayerFavourites"/>), from what the
        /// write found and left on disk. First, what the list held before it is a look at the disk: a favourite the
        /// layer owns that no longer stands as the layer left it, or that another copy moved since this instance
        /// last saw the list, was changed by someone else since, so it is no longer the layer's. Then every
        /// favourite the write added, took out or renamed: one the layer asked for
        /// (<paramref name="layerAsked"/>) becomes the layer's, with how the write left it; any other ends the
        /// layer's claim on it. A favourite the layer asked for that the write only moved is the layer's too: a
        /// removal that failed and the re-add after it reach the disk as one write that only moves it.
        /// </summary>
        /// <remarks>
        /// Ownership is per favourite and has no history (repair round four; Noel 2026-12-16 16:14): Escape puts
        /// an owned favourite back as the list at the layer's entry held it, so what the layer did to it along the
        /// way does not matter. A favourite the layer changed and then changed back simply stays owned; putting it
        /// back is then a no-op for its presence and name, and still puts it in its entry place.
        /// <para>Another running copy's MOVE of an owned favourite ends the claim, as its add, removal or rename
        /// does (repair round seven; Noel 2026-12-17, night question S1: "agreed", so Escape never undoes anything
        /// another copy did, one rule for every kind of outside change, matching his 2026-12-15 19:43 ruling, "I'd
        /// only undo what we did in the noise layer"). A swap of two neighbours, which is what one Move up or Move
        /// down makes, is a move of both (repair round fourteen; Noel 2026-12-18, night question S1: "agreed with
        /// recommendation"). It is seen at the look at the disk before this write, against
        /// the list this instance last saw there (<see cref="ForgetOverwrittenFavourites"/>,
        /// <see cref="MayHaveMoved"/>). A move this write itself makes is this instance's (Settings' Apply, Home, the
        /// menu), and ends no claim, as before: <paramref name="write"/>'s own change is judged by presence and name
        /// alone, and the list it left becomes the list last seen, so the next look does not read it as another
        /// copy's.</para>
        /// <para>The layer itself only ever adds or removes (its one favourite key, the toggle), so its own writes
        /// are judged by presence and name; a layer key that only moved a favourite would need its own rule.</para>
        /// </remarks>
        private void NoteFavouritesWrite(NoiseFavouritesWrite write, IReadOnlySet<(string Engine, string Model)> layerAsked)
        {
            if (_live is not { } snap) return;
            ForgetOverwrittenFavourites(snap, write.Before);
            var changed = ChangedFavourites(write.Before, write.After);
            foreach (var key in changed)
            {
                if (layerAsked.Contains(key)) snap.LayerFavourites[key] = CopyFavourite(NoiseFavouritesMerge.Find(write.After, key));
                else snap.LayerFavourites.Remove(key);
            }
            foreach (var key in layerAsked.Except(changed).Where(k => Moved(write.Before, write.After, k)))
                snap.LayerFavourites[key] = CopyFavourite(NoiseFavouritesMerge.Find(write.After, key));
            snap.FavouritesSeen = AudioOutputConfig.CopyNoiseFavourites(write.After);
        }

        /// <summary>
        /// Whether a write moved a favourite both lists hold: the favourites ahead of it, of those both lists hold,
        /// are not the same. Asked only of a favourite the layer asked for, never to end a claim.
        /// </summary>
        private static bool Moved(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after, (string Engine, string Model) key)
        {
            var a = before.Where(f => f != null).Select(NoiseFavouritesMerge.Key).ToList();
            var b = after.Where(f => f != null).Select(NoiseFavouritesMerge.Key).ToList();
            if (!a.Contains(key) || !b.Contains(key)) return false;
            var both = a.Intersect(b).ToHashSet();
            return !a.TakeWhile(k => k != key).Where(both.Contains).ToHashSet().SetEquals(b.TakeWhile(k => k != key).Where(both.Contains));
        }

        /// <summary>
        /// A look at the disk (<paramref name="onDisk"/>, before a write this instance makes, or at Escape). Drop
        /// every favourite the layer owns that the list on disk no longer holds as the layer left it (present or
        /// absent, and its name), and every one another running copy moved since this instance last saw the list
        /// (<see cref="NoiseSnapshot.FavouritesSeen"/>, judged by <see cref="MayHaveMoved"/>; repair round seven,
        /// Noel 2026-12-17, S1, and its swap rule, repair round fourteen, Noel 2026-12-18, S1): another writer
        /// changed it, and the layer does not take back what it did not do.
        /// The look then becomes the list last seen. (A favourite another copy took out and put back exactly as it
        /// was, or moved and moved back, between two looks cannot be told apart from one nobody touched; nothing on
        /// disk records who wrote an entry.)
        /// </summary>
        private static void ForgetOverwrittenFavourites(NoiseSnapshot snap, IReadOnlyList<NoiseFavourite> onDisk)
        {
            var moved = MayHaveMoved(snap.FavouritesSeen, onDisk);
            foreach (var key in snap.LayerFavourites.Keys.ToList())
                if (!SameFavouriteState(snap.LayerFavourites[key], NoiseFavouritesMerge.Find(onDisk, key)) || moved.Contains(key))
                    snap.LayerFavourites.Remove(key);
            snap.FavouritesSeen = AudioOutputConfig.CopyNoiseFavourites(onDisk);
        }

        /// <summary>
        /// The favourites a change from <paramref name="before"/> to <paramref name="after"/> may have moved: of the
        /// favourites both lists hold, those that SOME fewest-moves explanation of the new order moves (the broad
        /// reading; repair round fourteen, Noel 2026-12-18, night question S1: "agreed with recommendation", so a
        /// swap of two neighbours is a move of both and Escape never undoes another copy's Move up or Move down).
        /// Two lists show only which pairs changed their order, not who moved. One favourite moved past several
        /// others is the only one any explanation moves, so the others whose place in the list merely shifted are
        /// not among these. Where the change is ambiguous, every favourite some explanation moves is: both
        /// neighbours of a swap, and in a reversal every favourite reversed. In fewest-moves terms: the favourites
        /// left in place by an explanation form a longest common subsequence of the two orders, so a favourite may
        /// have moved when at least one longest common subsequence leaves it out. (Repair round seven built the
        /// narrow reading, in no longest common subsequence at all, under which a swap moved neither.) Additions,
        /// removals and renames are not moves.
        /// </summary>
        internal static HashSet<(string Engine, string Model)> MayHaveMoved(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after)
        {
            var was = before.Where(f => f != null).Select(NoiseFavouritesMerge.Key).Distinct().ToList();
            var now = after.Where(f => f != null).Select(NoiseFavouritesMerge.Key).Distinct().ToList();
            var both = was.Intersect(now).ToHashSet();
            var a = was.Where(both.Contains).ToList();
            var b = now.Where(both.Contains).ToList();
            int n = a.Count;
            var moved = new HashSet<(string Engine, string Model)>();
            if (n < 2 || a.SequenceEqual(b)) return moved;
            // prefix[i, j]: the longest common subsequence of a's first i and b's first j; suffix[i, j]: of a from i and b from j.
            var prefix = new int[n + 1, n + 1];
            var suffix = new int[n + 2, n + 2];
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= n; j++)
                    prefix[i, j] = a[i - 1] == b[j - 1] ? prefix[i - 1, j - 1] + 1 : Math.Max(prefix[i - 1, j], prefix[i, j - 1]);
            for (int i = n - 1; i >= 0; i--)
                for (int j = n - 1; j >= 0; j--)
                    suffix[i, j] = a[i] == b[j] ? suffix[i + 1, j + 1] + 1 : Math.Max(suffix[i + 1, j], suffix[i, j + 1]);
            int longest = prefix[n, n];
            for (int i = 0; i < n; i++)
            {
                // The longest common subsequence that leaves this favourite out: the best of a's favourites before it
                // against some start of b, joined to the best of a's favourites after it against the rest of b (a
                // common subsequence's earlier part comes earlier in b too, so some cut c of b separates the two).
                // When that is as long as the longest, some fewest-moves explanation moves this favourite.
                int without = 0;
                for (int c = 0; c <= n; c++) without = Math.Max(without, prefix[i, c] + suffix[i + 1, c]);
                if (without == longest) moved.Add(a[i]);
            }
            return moved;
        }

        /// <summary>Whether a favourite stands the same in two readings: absent from both, or present in both with the same name.</summary>
        private static bool SameFavouriteState(NoiseFavourite? a, NoiseFavourite? b) =>
            a == null ? b == null : b != null && (a.Name ?? "") == (b.Name ?? "");

        private static NoiseFavourite? CopyFavourite(NoiseFavourite? f) =>
            f == null ? null : new NoiseFavourite { EngineId = f.EngineId, Model = f.Model, Name = f.Name };

        /// <summary>The favourites a write added, took out or renamed (a move alone is not among them; see <see cref="NoteFavouritesWrite"/>).</summary>
        private static List<(string Engine, string Model)> ChangedFavourites(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after) =>
            before.Concat(after).Where(f => f != null).Select(NoiseFavouritesMerge.Key).Distinct()
                .Where(k => !SameFavouriteState(NoiseFavouritesMerge.Find(before, k), NoiseFavouritesMerge.Find(after, k)))
                .ToList();

        /// <summary>
        /// The list as it stands where every instance reads it, through the one writer with nothing to change, which
        /// writes nothing; this config's own copy when no store is wired (a test) or the file cannot be read.
        /// <paramref name="read"/> says which. <paramref name="unknown"/> says the store is wired and could not read
        /// the file (repair round five, Codex's fourth recheck): the copy returned is then only this instance's
        /// view, never evidence of what is on disk, so no claim may end and nothing may be written from it.
        /// </summary>
        private List<NoiseFavourite> FavouritesOnDisk(AudioOutputConfig config, out bool read, out bool unknown)
        {
            var found = PersistFavourites?.Invoke(Array.Empty<NoiseFavourite>(), Array.Empty<NoiseFavourite>());
            read = found != null;
            unknown = PersistFavourites != null && found == null;
            if (found == null) return AudioOutputConfig.CopyNoiseFavourites(config.NoiseFavourites);
            // Every caller makes the copy the list on disk (the layer's entry, Escape), so a change that failed to
            // save is either there by now or gone from the copy too: nothing is left to try again.
            _unsavedFavourites = null;
            return AudioOutputConfig.CopyNoiseFavourites(found.After);
        }

        /// <summary>
        /// This copy takes <paramref name="list"/> (the layer's entry, Escape), and knows it as the list on disk when
        /// it was read there. Returns whether the copy's list changed.
        /// </summary>
        private static bool TakeFavourites(AudioOutputConfig config, List<NoiseFavourite> list, bool onDisk)
        {
            bool changed = !NoiseFavouritesMerge.Same(list, config.NoiseFavourites);
            if (changed) config.NoiseFavourites = AudioOutputConfig.CopyNoiseFavourites(list);
            if (onDisk) config.NoteNoiseFavouritesOnDisk(list);
            return changed;
        }

        /// <summary>
        /// Escape's put-back of the favourites (repair round four; Noel 2026-12-16 16:14): every favourite the layer
        /// still owns goes back to how the list at the layer's entry held it (<see cref="NoiseSnapshot.Favourites"/>),
        /// present or absent, with its entry name, in its entry place; everything else stays exactly as it stands on
        /// disk now. Nothing is replayed, so the order the layer's presses came in does not matter. Written through
        /// the one writer. Returns the write, or null when nothing was owned, nothing needed changing, or the write
        /// failed; <paramref name="standing"/> is the list on disk afterwards, read even when the layer owns nothing
        /// (<paramref name="onDisk"/>: it was read or written there, not this copy's own when no store answered).
        /// </summary>
        private NoiseFavouritesWrite? PutBackLayerFavourites(NoiseSnapshot snap, AudioOutputConfig config, out List<NoiseFavourite> standing, out bool onDisk)
        {
            // Read whether or not the layer owns anything: the closing sentence is chosen from the list that
            // stands after the put-back, and another instance may have changed it (repair round two, Step 2).
            var start = FavouritesOnDisk(config, out onDisk, out bool unknown);
            standing = start;
            if (snap.LayerFavourites.Count == 0) return null;
            if (unknown)
            {
                // The file could not be read (repair round five): no claim is judged from this copy, and nothing is
                // put back, so the layer's own changes stay where they were last known to be. The closing sentence
                // compares this copy with the entry list: a favourite the layer still owns and could not put back
                // leaves the copy unlike the entry list (putting back onto the entry list itself changes nothing),
                // so the close says some noise settings stay changed, and never "closed" alone.
                snap.LayerFavourites.Clear();
                return null;
            }
            ForgetOverwrittenFavourites(snap, start);
            var target = PutBackFromEntry(start, snap.Favourites, snap.LayerFavourites.Keys.ToHashSet());
            snap.LayerFavourites.Clear();
            if (NoiseFavouritesMerge.Same(start, target)) return null;
            var write = PersistFavourites == null ? new NoiseFavouritesWrite(start, target) : PersistFavourites(start, target);
            if (write != null) { standing = AudioOutputConfig.CopyNoiseFavourites(write.After); onDisk = PersistFavourites != null; }
            return write;
        }

        /// <summary>
        /// The list on disk (<paramref name="onDisk"/>) with each favourite in <paramref name="owned"/> put back as
        /// <paramref name="atEntry"/> held it. The owned favourites are taken out; then each one the entry list
        /// held is put back with its entry name, in the entry list's order, after the nearest favourite that comes
        /// before it in the entry list and is already in the result, else before the nearest one that comes after
        /// it there, else at the front. An owned favourite the entry list did not hold stays out. Every other
        /// favourite keeps its name and the order it has on disk. A new list of copies.
        /// </summary>
        internal static List<NoiseFavourite> PutBackFromEntry(IReadOnlyList<NoiseFavourite> onDisk, IReadOnlyList<NoiseFavourite> atEntry,
                                                              IReadOnlySet<(string Engine, string Model)> owned)
        {
            var result = AudioOutputConfig.CopyNoiseFavourites(onDisk.Where(f => f != null && !owned.Contains(NoiseFavouritesMerge.Key(f))));
            var entry = AudioOutputConfig.CopyNoiseFavourites(atEntry);
            int At(int e) => result.FindIndex(f => NoiseFavouritesMerge.Key(f) == NoiseFavouritesMerge.Key(entry[e]));
            for (int i = 0; i < entry.Count; i++)
            {
                if (!owned.Contains(NoiseFavouritesMerge.Key(entry[i])) || At(i) >= 0) continue;
                int place = -1;
                for (int j = i - 1; j >= 0 && place < 0; j--) if (At(j) is int k and >= 0) place = k + 1;
                for (int j = i + 1; j < entry.Count && place < 0; j++) if (At(j) is int k and >= 0) place = k;
                result.Insert(Math.Max(place, 0), entry[i]);
            }
            return result;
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
            // An engine this computer cannot run may be one (#768): nothing is turned
            // on, and the list goes with the settings to a computer that may run it.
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
        public void Step(int direction, string source) => Step(direction, source, null);

        /// <param name="waited">The press waited for the first look at the computer: the favourites it stepped from and to. It is about those, not their places in a list that may have changed.</param>
        private void Step(int direction, string source, (NoiseFavourite? From, NoiseFavourite To)? waited)
        {
            // The once-per-session "no favourites" sentence and the step's own
            // answer are one utterance, so the answer cannot cut it (#1110).
            using var oneUtterance = OneUtterance();
            using var ownedRx = OwnRx(source); // the layer's own receive change, for its Escape (#1150)
            var list = StepList();
            if (waited is { } gone && PlaceOf(gone.To, list) < 0) { _stepIndex = gone.From is { } stay ? PlaceOf(stay, list) : -1; return; } // taken out: the next press goes on from where it was
            if (list.Count == 0) return;
            DropWaitingPress(DenoiseDirection.Receive);
            if (Favourites.Count == 0 && !_toldNoFavourites)
            {
                _toldNoFavourites = true;
                Say(Lexicon.Get("audio.noise_surface.no_favourites", VerbosityLevel.Chatty), SpeechSubject.NoiseFavourite, VerbosityLevel.Chatty);
            }
            if (_stepIndex < 0 || _stepIndex >= list.Count)
                _stepIndex = Current == null ? -1 : list.ToList().FindIndex(f => f.EngineId == Current);
            NoiseFavourite? from = _stepIndex >= 0 && _stepIndex < list.Count ? list[_stepIndex] : null;
            int next = _stepIndex < 0 ? (direction > 0 ? 0 : list.Count - 1) : ((_stepIndex + Math.Sign(direction)) % list.Count + list.Count) % list.Count;
            if (waited is { } press) (from, next) = (press.From, PlaceOf(press.To, list));
            _stepIndex = next;
            var to = list[next];
            var e = _catalog.Find(to.EngineId);
            if (e == null) return;
            if (!IsOn(e.Id) && WaitsForFirstLook(e, DenoiseDirection.Receive, () => Step(direction, source, (from, to)))) return;
            if (!NeverTheCursor(e.Id)) { Current = e.Id; CurrentLeverIndex = 0; }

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

        /// <summary>Where a favourite is in a list now, or -1.</summary>
        private static int PlaceOf(NoiseFavourite f, IReadOnlyList<NoiseFavourite> list) =>
            list.ToList().FindIndex(x => NoiseFavouritesMerge.Key(x) == NoiseFavouritesMerge.Key(f));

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
            if (NotOnThisComputer(e)) { speakWhy = () => RefuseNotHere(e, DenoiseDirection.Receive); return false; }
            var reason = SafeAvailability(e, model);
            if (reason is Unavailability.None or Unavailability.HelperNotRunning) return true; // not running yet: choosing it starts it
            // It did not start, or Windows did not answer: choosing it looks again and tries (#768), as on transmit.
            if (reason == Unavailability.InitFailed && e.LookAgain != null) return true;
            speakWhy = () => SpeakUnavailable(e, reason, kept: false);
            return false;
        }
    }
}
