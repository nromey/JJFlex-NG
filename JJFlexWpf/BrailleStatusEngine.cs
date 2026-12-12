using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Windows.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf
{
    /// <summary>
    /// Pushes a compact radio status line to a connected braille display via
    /// ScreenReaderOutput.Braille().
    /// Focus-aware: only pushes when FreqOut (home position) has keyboard focus.
    /// Priority-based field packing fits available cells.
    /// Sprint 25 Phase 8.
    /// </summary>
    public class BrailleStatusEngine
    {
        private FlexBase? _rig;
        private readonly DispatcherTimer _timer;
        private bool _homePositionFocused;
        private string _lastPushed = "";

        /// <summary>Whether braille status line is enabled.</summary>
        public bool Enabled { get; set; }

        /// <summary>Braille display cell count (20, 32, 40, 80).</summary>
        public int CellCount { get; set; } = 40;

        /// <summary>Which fields to include on the braille display.</summary>
        public BrailleFields EnabledFields { get; set; } = BrailleFields.All;

        public BrailleStatusEngine()
        {
            // 500 ms tick. Shorter than the original 1 s so NVDA's own
            // focus/caret-driven braille redraws can't reclaim the display for
            // more than half a second before we reassert ownership.
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _timer.Tick += (s, e) => PushStatus();
        }

        /// <summary>
        /// Wire to a connected radio. Call after radio connection.
        /// </summary>
        public void SetRig(FlexBase? rig)
        {
            _rig = rig;
        }

        /// <summary>
        /// Call when FreqOut gains keyboard focus (home position).
        /// Starts the braille push timer.
        /// </summary>
        public void OnHomePositionFocused()
        {
            _homePositionFocused = true;
            if (Enabled && !_timer.IsEnabled)
            {
                PushStatus(); // immediate update
                _timer.Start();
            }
        }

        /// <summary>
        /// Call when focus leaves FreqOut (user navigating menus, dialogs, etc.).
        /// Stops the braille push timer to let NVDA own the display.
        /// </summary>
        public void OnHomePositionBlurred()
        {
            _homePositionFocused = false;
            _timer.Stop();
        }

        /// <summary>
        /// Build and push the braille status string.
        /// </summary>
        private void PushStatus()
        {
            if (!Enabled || !_homePositionFocused || _rig == null) return;

            try
            {
                if (!ScreenReaderOutput.HasBraille) return;

                // Always push on every tick regardless of whether the status
                // string changed since last push. The _lastPushed guard was
                // causing NVDA's own braille redraws (caret/focus tracking) to
                // reclaim the display during stable radio state, since we
                // weren't re-asserting ownership. Driver-side diffs against
                // the last pin state mean identical pushes cost effectively
                // nothing on the wire.
                string status = BuildBrailleStatus();
                Radios.ScreenReaderOutput.Braille(status);
                _lastPushed = status;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"BrailleStatusEngine.PushStatus: {ex.Message}");
            }
        }

        /// <summary>
        /// The frequency as brailled: megahertz to three places, five on a wide
        /// display, and the repeater offset's "+" or "-" straight after it while
        /// one is in force (#1288, decision 7 and Noel's note of 2026-11-24
        /// 06:00: "147.135+"). The frequency stays the slice's. Pure.
        /// </summary>
        internal static string FrequencyCells(ulong freq, bool wide, string? offsetMark)
        {
            double mhz = freq / 1_000_000.0;
            // Wide displays get 2 extra decimal places
            return (wide ? mhz.ToString("F5") : mhz.ToString("F3")) + (offsetMark ?? "");
        }

        /// <summary>
        /// Build a display-size-aware braille status string.
        /// Content and formatting adapt to CellCount:
        ///   20 cells: freq + mode (critical minimum)
        ///   32 cells: freq + mode + meter + slice
        ///   40 cells: all fields, compact labels (current default behavior)
        ///   80 cells: all fields, full labels with extra spacing
        /// </summary>
        private string BuildBrailleStatus()
        {
            if (_rig == null) return "";

            var parts = new List<string>();
            bool tx = _rig.Transmit;
            bool wide = CellCount >= 80;
            string sep = wide ? "  " : " "; // double spacing for wide displays

            // --- Mandatory: Frequency + Mode (all profiles) ---
            ulong freq = tx ? _rig.TXFrequency : _rig.VirtualRXFrequency;
            if (freq > 0)
                parts.Add(FrequencyCells(freq, wide, _rig.ShownFrequencyOffsetMark));

            string mode = _rig.Mode ?? "";
            if (!string.IsNullOrEmpty(mode))
                parts.Add(mode);

            // --- 20-cell profile: stop here (freq + mode only) ---
            if (CellCount <= 20)
                return PackParts(parts, sep);

            // --- 32+ cells: add primary meter + slice ---
            if (!tx && EnabledFields.HasFlag(BrailleFields.SMeter))
            {
                int s = _rig.SMeter;
                // The arithmetic comes from SMeterReading, which is the one
                // place that knows SMeter returns dB-over-S9 PLUS 9. The two
                // braille renderings differ from each other and from speech on
                // purpose — cells are scarce — but none of them re-derives
                // the excess.
                if (wide)
                    parts.Add(SMeterReading.IsOverS9(s)
                        ? $"S9+{SMeterReading.ExcessOverS9(s)}dB"
                        : $"S{s}");
                else
                    parts.Add(SMeterReading.IsOverS9(s)
                        ? $"SM9+{SMeterReading.ExcessOverS9(s)}"
                        : $"SM{s}");
            }

            if (EnabledFields.HasFlag(BrailleFields.Slice) && _rig.MyNumSlices > 1)
            {
                string letter = _rig.ActiveSliceLetter;
                if (!string.IsNullOrEmpty(letter))
                    parts.Add(wide ? $"Slice {letter}" : letter);
            }

            // --- 32-cell profile: stop here (freq + mode + meter + slice) ---
            if (CellCount <= 32)
                return PackParts(parts, sep);

            // --- 40+ cells: add TX meters, DSP flags ---
            if (tx && EnabledFields.HasFlag(BrailleFields.SWR))
            {
                // ComputedSWR, not the radio's raw SWRValue meter, which read
                // 1.008 with 76 percent of the power coming back off an empty
                // port. For a blind operator braille IS the display. When
                // there is no reading the cell says so rather than vanishing.
                parts.Add(SwrReadout.BrailleCell(_rig.ComputedSWR, wide));
            }

            if (tx && EnabledFields.HasFlag(BrailleFields.Power))
            {
                // Was a local dBm-to-watts truncation with `if (watts > 0)`, so
                // sub-watt drive didn't just read zero — the power cell vanished
                // from the line entirely while the radio was making RF.
                float watts = _rig.ForwardPowerWatts;
                string w = FlexBase.FormatForwardPowerCompact(watts);
                if (w != "0")
                    parts.Add(wide ? $"{w}W" : $"PW{w}");
            }

            if (tx && EnabledFields.HasFlag(BrailleFields.ALC))
            {
                float alc = _rig.ALC;
                parts.Add(wide ? $"ALC {(int)alc}" : $"AL{(int)alc}");
            }

            if (EnabledFields.HasFlag(BrailleFields.DSPFlags))
            {
                if (_rig.NoiseReduction == FlexBase.OffOnValues.on)
                    parts.Add("NR");
                if (_rig.NoiseBlanker == FlexBase.OffOnValues.on)
                    parts.Add("NB");
            }

            return PackParts(parts, sep);
        }

        /// <summary>
        /// Pack parts into exactly CellCount characters, truncating if needed.
        /// </summary>
        private string PackParts(List<string> parts, string separator)
        {
            var sb = new StringBuilder();
            foreach (var part in parts)
            {
                if (sb.Length > 0)
                {
                    if (sb.Length + separator.Length + part.Length > CellCount)
                        break;
                    sb.Append(separator);
                }
                sb.Append(part);
            }

            while (sb.Length < CellCount)
                sb.Append(' ');

            return sb.ToString(0, CellCount);
        }

        /// <summary>
        /// Start/stop the timer based on current Enabled state.
        /// </summary>
        public void UpdateTimerState()
        {
            if (Enabled && _homePositionFocused)
            {
                if (!_timer.IsEnabled) _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }
    }

    /// <summary>
    /// Flags for which fields to show on braille display.
    /// </summary>
    [Flags]
    public enum BrailleFields
    {
        None = 0,
        SMeter = 1,
        SWR = 2,
        Power = 4,
        ALC = 8,
        DSPFlags = 16,
        Slice = 32,
        Compression = 64,
        Voltage = 128,
        All = SMeter | SWR | Power | ALC | DSPFlags | Slice
    }
}
