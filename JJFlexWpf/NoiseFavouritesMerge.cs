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
    /// changed, and each pair of entries it already had whose order it changed takes its order. Anything it never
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

            // Rearranged: only the pairs of entries it already had whose order the writer changed (repair round
            // two, Codex's recheck: putting its whole order back undid another instance's move of a different
            // pair). Every other pair keeps the order the list holds now. Before the additions (repair round
            // three, Codex's second recheck: an add placed before an entry the same write then moved stayed
            // where that entry had been), so each one is placed against its neighbours where they end up.
            Reorder(result, was, want, wasKeys, wantKeys);

            // Added: before the next of the writer's entries the list holds, else at the end (a new favourite
            // is added at the end, so it stays last; one Escape puts back goes back before its old neighbour),
            // in the writer's order, after its moves.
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
            return result;
        }

        /// <summary>
        /// Put the entries the writer had before and still has into an order that keeps every relative move the
        /// writer made (a pair whose order differs between <paramref name="was"/> and <paramref name="want"/>), and
        /// otherwise the order <paramref name="result"/> holds now, in the places those entries hold. An entry
        /// the writer never saw, or added, keeps its place. When a pair the writer moved and the list's own order
        /// of other pairs cannot all stand (they would go round in a circle), the writer's move wins: it is the
        /// later writer. So of two writers that moved one pair in opposite directions, the later one wins.
        /// </summary>
        private static void Reorder(List<NoiseFavourite> result, List<NoiseFavourite> was, List<NoiseFavourite> want,
                                    HashSet<(string, string)> wasKeys, HashSet<(string, string)> wantKeys)
        {
            var kept = result.Select(Key).Where(k => wasKeys.Contains(k) && wantKeys.Contains(k)).ToList();   // in the list's order
            var wasAt = was.Select(Key).Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
            var wantAt = want.Select(Key).Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
            // "a before b" edges: the writer's moves first, which agree with one order and so never form a circle.
            var first = new HashSet<((string, string) A, (string, string) B)>();
            var moved = new HashSet<((string, string), (string, string))>();
            for (int i = 0; i < kept.Count; i++)
                for (int j = i + 1; j < kept.Count; j++)
                {
                    var (a, b) = (kept[i], kept[j]);
                    bool before = wasAt[a] < wasAt[b], after = wantAt[a] < wantAt[b];
                    if (before == after) continue;
                    first.Add(after ? (a, b) : (b, a));
                    moved.Add((a, b));
                }
            if (first.Count == 0) return;   // the writer moved nothing
            // Then the list's own order for every other pair, each only where it closes no circle.
            for (int i = 0; i < kept.Count; i++)
                for (int j = i + 1; j < kept.Count; j++)
                {
                    var (a, b) = (kept[i], kept[j]);
                    if (!moved.Contains((a, b)) && !Reaches(first, b, a)) first.Add((a, b));
                }
            // Lay them out: each time, the first entry (in the list's order) that nothing still waiting must precede.
            var order = new List<(string, string)>();
            var waiting = new List<(string, string)>(kept);
            while (waiting.Count > 0)
            {
                var next = waiting.First(k => !waiting.Any(o => o != k && first.Contains((o, k))));
                order.Add(next);
                waiting.Remove(next);
            }
            var slots = Enumerable.Range(0, result.Count).Where(i => kept.Contains(Key(result[i]))).ToList();
            var byKey = result.ToDictionary(Key);
            for (int s = 0; s < slots.Count; s++) result[slots[s]] = byKey[order[s]];
        }

        /// <summary>Whether the "before" edges lead from <paramref name="from"/> to <paramref name="to"/>.</summary>
        private static bool Reaches(HashSet<((string, string) A, (string, string) B)> edges, (string, string) from, (string, string) to)
        {
            var seen = new HashSet<(string, string)> { from };
            var stack = new Stack<(string, string)>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                var at = stack.Pop();
                if (at == to) return true;
                foreach (var e in edges)
                    if (e.A == at && seen.Add(e.B)) stack.Push(e.B);
            }
            return false;
        }
    }
}
