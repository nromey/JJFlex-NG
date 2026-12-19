using System.Collections.Generic;
using System.Threading;

namespace Radios
{
    public partial class FlexBase
    {
        /// <summary>
        /// <see cref="VFOToSlice"/>'s record of which positions are missing
        /// now. Created on first use, so a radio object built any way has one.
        /// </summary>
        private SliceLookupMisses _sliceLookupMisses;
    }

    /// <summary>
    /// Decides which slice-lookup misses earn a trace line: the first miss of
    /// a run for each VFO position, and the hit that ends it, never the
    /// misses in between.
    /// </summary>
    /// <remarks>
    /// <para>The remote audio loop asks for the transmit VFO's slice on every
    /// pass. With split turned on and only one slice, that position named no
    /// slice, and a warning per miss wrote about 2.5 GB of trace in two
    /// minutes (measured 2026-12-18 on an 8600). A miss is a state, so it is
    /// traced as one: where it starts and where it ends.</para>
    /// <para>A run that is still open when the number of slices changes is
    /// traced again with the new count, because that is a new situation the
    /// reader of a trace needs to see; the run's count starts over.</para>
    /// <para>Thread-safe: lookups come from the audio thread, the command
    /// queue and the UI. A hit with no run open anywhere takes no lock.</para>
    /// </remarks>
    internal sealed class SliceLookupMisses
    {
        private sealed class Run
        {
            public int Slices;
            public long Misses;
        }

        private readonly object _lock = new object();
        private readonly Dictionary<int, Run> _open = new Dictionary<int, Run>();
        private int _openCount;

        /// <summary>
        /// Note one lookup of <paramref name="vfo"/>: whether it named a slice,
        /// and how many slices there were. Returns the line to trace, or null
        /// for none.
        /// </summary>
        public string Note(int vfo, bool found, int slices)
        {
            if (found && Volatile.Read(ref _openCount) == 0) return null;
            lock (_lock)
            {
                if (found)
                {
                    if (!_open.Remove(vfo, out Run ended)) return null;
                    Volatile.Write(ref _openCount, _open.Count);
                    return $"VFOToSlice: vfo={vfo} names a slice again, slices={slices}, after {ended.Misses} lookups that found none";
                }

                if (_open.TryGetValue(vfo, out Run run))
                {
                    if (run.Slices == slices)
                    {
                        run.Misses++;
                        return null;
                    }
                    long before = run.Misses;
                    run.Slices = slices;
                    run.Misses = 1;
                    return $"VFOToSlice:null for vfo={vfo} slices={slices}, still no slice after {before} lookups; the slice count changed";
                }

                _open[vfo] = new Run { Slices = slices, Misses = 1 };
                Volatile.Write(ref _openCount, _open.Count);
                return $"VFOToSlice:null for vfo={vfo} slices={slices}; further lookups of this position are not traced until it names a slice or the slice count changes";
            }
        }
    }
}
