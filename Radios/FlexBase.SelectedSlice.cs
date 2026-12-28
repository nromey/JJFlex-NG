using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// FlexBase, the selected slice changing (#960, batch 14 repair round 3).
    /// </summary>
    public partial class FlexBase
    {
        /// <summary>
        /// Raised when the radio reports one of OUR slices as the active
        /// (selected) one, after its facts are committed. Selecting an existing
        /// slice raises the slice's Active and the radio's ActiveSlice, never
        /// <see cref="ModeChanged"/>, so a surface built for the selected
        /// slice's mode (the Filter menu's preset rows) listens to both. Raised
        /// on the radio's thread.
        /// </summary>
        public event Action ActiveSliceChanged;

        private void RaiseActiveSliceChanged() => ActiveSliceChanged?.Invoke();

        /// <summary>
        /// One of our slices' receive filter, 0 and 0 when there is no such
        /// slice. <see cref="FilterLow"/> reads the ACTIVE slice, and a change
        /// of <see cref="RXVFO"/> only queues the command that makes the new
        /// slice active, so right after a jump that is still the old one (#1575).
        /// </summary>
        public (int Low, int High) GetVFOFilter(int vfo)
        {
            var slice = VFOToSlice(vfo);
            return slice == null ? (0, 0) : (slice.FilterLow, slice.FilterHigh);
        }

        /// <summary>
        /// Queue a write for one of our slices. The slice is taken now, when it
        /// was asked for: which one is active, and at which position each
        /// stands, may both have changed by the time the queue runs (#1575).
        /// Nothing is written to a slice that is no longer ours by then, whose
        /// number may be another's.
        /// </summary>
        private void EnqueueForSlice(int vfo, Action<Slice> write, string name)
        {
            Slice s = VFOToSlice(vfo);
            if (s == null) return;
            q.Enqueue((FunctionDel)(() =>
            {
                lock (mySlices)
                {
                    if (mySlices.Contains(s)) write(s);
                }
            }), name);
        }

        /// <summary>
        /// Set one of our slices' receive filter: <see cref="SetFilter(int, int, Action{FilterApplied})"/>
        /// for the slice at <paramref name="vfo"/> now, whichever is active when the queue runs.
        /// </summary>
        public void SetVFOFilter(int vfo, int low, int high, Action<FilterApplied> applied = null)
        {
            Slice s = VFOToSlice(vfo);
            SetFilterOf(() => { lock (mySlices) return s != null && mySlices.Contains(s) ? s : null; }, low, high, applied);
        }
    }
}
