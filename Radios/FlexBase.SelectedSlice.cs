using System;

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
    }
}
