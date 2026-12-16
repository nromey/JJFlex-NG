using System;
using System.Collections.Generic;
using System.Linq;

namespace JJFlexWpf
{
    /// <summary>
    /// What one call to the shared favourites' one writer (<see cref="AudioOutputConfig.WriteNoiseFavourites"/>)
    /// found and left: the list on disk just before it, and just after it. What the write really changed is the
    /// difference between the two, not what the caller asked for (repair round two, Codex's recheck of the words
    /// branch): an add the merge found already there changed nothing. The two are the same when nothing changed.
    /// </summary>
    public sealed record NoiseFavouritesWrite(IReadOnlyList<NoiseFavourite> Before, IReadOnlyList<NoiseFavourite> After)
    {
        /// <summary>Whether the write changed the list on disk.</summary>
        public bool Changed => !NoiseFavouritesMerge.Same(Before, After);
    }

    /// <summary>
    /// How one writer's change to the shared noise favourites lands on the list as it stands now (Sprint 49 words
    /// repair, Codex's blocker 1). The favourites are one list for every radio (night question S2, Noel 2026-12-13),
    /// kept in the settings root's audioConfig.xml, and more than one thing can hold a copy of it: a second running
    /// instance, Settings, the noise layer's entry picture. A copy is a view from some earlier moment, so a writer
    /// never puts its whole copy back. It says what it started from and what it wants, and only the difference is
    /// applied to the current list: entries it took out come out, entries it added go in, a name it changed is
    /// changed, and when it rearranged entries it already had, those entries take its order. Anything it never
    /// saw (another instance's favourite, a change from Home while the layer was open) is left where it is.
    /// </summary>
    /// <remarks>
    /// A favourite is identified by its engine and its model, exactly; the name is what a rename changes. When
    /// nothing changed underneath the writer, the result is exactly the writer's list.
    /// </remarks>
    internal static class NoiseFavouritesMerge
    {
        /// <summary>What identifies a favourite: its engine and its model, exactly. The name is what a rename changes.</summary>
        internal static (string Engine, string Model) Key(NoiseFavourite f) => (f.EngineId ?? "", f.Model ?? "");

        /// <summary>The favourite with this key in a list, or null when the list does not hold it.</summary>
        internal static NoiseFavourite? Find(IEnumerable<NoiseFavourite>? list, (string Engine, string Model) key) =>
            (list ?? Enumerable.Empty<NoiseFavourite>()).FirstOrDefault(f => f != null && Key(f) == key);

        private static NoiseFavourite Copy(NoiseFavourite f) => new() { EngineId = f.EngineId, Model = f.Model, Name = f.Name };

        /// <summary>The list with no null entries and no repeated favourite (the first is kept), as copies.</summary>
        private static List<NoiseFavourite> Clean(IEnumerable<NoiseFavourite>? list)
        {
            var seen = new HashSet<(string, string)>();
            var result = new List<NoiseFavourite>();
            foreach (var f in list ?? Enumerable.Empty<NoiseFavourite>())
                if (f != null && seen.Add(Key(f))) result.Add(Copy(f));
            return result;
        }

        /// <summary>Whether two lists hold the same favourites, with the same names, in the same order.</summary>
        internal static bool Same(IEnumerable<NoiseFavourite>? a, IEnumerable<NoiseFavourite>? b) =>
            Seq(a).SequenceEqual(Seq(b));

        private static IEnumerable<(string, string, string)> Seq(IEnumerable<NoiseFavourite>? list) =>
            (list ?? Enumerable.Empty<NoiseFavourite>()).Where(f => f != null).Select(f => (f.EngineId ?? "", f.Model ?? "", f.Name ?? ""));

        /// <summary>
        /// The current list with the change from <paramref name="before"/> to <paramref name="after"/> applied to it.
        /// A new list of copies; none of the three arguments is changed.
        /// </summary>
        internal static List<NoiseFavourite> Merge(IEnumerable<NoiseFavourite>? before, IEnumerable<NoiseFavourite>? after,
                                                   IEnumerable<NoiseFavourite>? current)
        {
            var was = Clean(before);
            var want = Clean(after);
            var result = Clean(current);
            if (Same(was, want)) return result;          // this writer changed nothing
            if (Same(was, result)) return want;          // nothing changed underneath it

            var wasKeys = new HashSet<(string, string)>(was.Select(Key));
            var wantKeys = new HashSet<(string, string)>(want.Select(Key));

            // Taken out.
            result.RemoveAll(f => wasKeys.Contains(Key(f)) && !wantKeys.Contains(Key(f)));

            // Renamed.
            foreach (var f in want)
            {
                var old = was.FirstOrDefault(x => Key(x) == Key(f));
                if (old == null || old.Name == f.Name) continue;
                if (result.FirstOrDefault(x => Key(x) == Key(f)) is { } here) here.Name = f.Name;
            }

            // Added: before the next of the writer's entries the list holds, else at the end (a new favourite
            // is added at the end, so it stays last; one Escape puts back goes back before its old neighbour).
            for (int i = 0; i < want.Count; i++)
            {
                var f = want[i];
                if (wasKeys.Contains(Key(f)) || result.Any(x => Key(x) == Key(f))) continue;
                int at = result.Count;
                for (int j = i + 1; j < want.Count; j++)
                {
                    int k = result.FindIndex(x => Key(x) == Key(want[j]));
                    if (k >= 0) { at = k; break; }
                }
                result.Insert(at, Copy(f));
            }

            // Rearranged: only when the writer moved entries it already had. Its entries then take its order,
            // in the places they hold; an entry it never saw keeps its place.
            var keptBefore = was.Where(f => wantKeys.Contains(Key(f))).Select(Key).ToList();
            var keptAfter = want.Where(f => wasKeys.Contains(Key(f))).Select(Key).ToList();
            if (!keptBefore.SequenceEqual(keptAfter))
            {
                var slots = Enumerable.Range(0, result.Count).Where(i => wantKeys.Contains(Key(result[i]))).ToList();
                var byKey = result.ToDictionary(Key);
                var order = want.Select(Key).Where(byKey.ContainsKey).ToList();
                for (int s = 0; s < slots.Count; s++) result[slots[s]] = byKey[order[s]];
            }
            return result;
        }
    }
}
