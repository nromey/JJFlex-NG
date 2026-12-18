using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace JJFlexWpf.Controls;

/// <summary>
/// WPF replacement for RadioPane.vb — minimal radio status pane for Logging Mode.
/// Shows frequency, mode, band, and tune step from the connected radio.
///
/// Key behavior, one tuning model (#1429 step 6, design 11, Q11 "keep it
/// minimal"):
/// - Tab cycles through the read-only boxes (Freq, Mode, Band, steps), and
///   plain arrows read them, as arrows do in read-only text
/// - Ctrl+Up/Down tune by the operator's coarse step and Shift+Up/Down by
///   the fine step, through FreqOutHandlers.TuneByStep, so refusals, band
///   edges and speech are what they are everywhere
/// - Ctrl+F opens the Ctrl+F box, which reads through the one reader and
///   waits for the radio's answer
///
/// Until step 6 the pane had a tuning vocabulary of its own: plain Up and
/// Down tuned by a private step, Shift by ten of them, Left and Right
/// changed that step from a private list, and it wrote the radio's
/// frequency directly. The steps are changed where they are changed
/// everywhere: the Tuning Steps list, or the JJ key's tuning layer.
///
/// This is a "peek at the radio" during logging — exit Logging Mode for full control.
///
/// Sprint 8 Phase 8.8.
/// </summary>
public partial class RadioPaneControl : UserControl
{
    #region Delegates (rig wiring)

    /// <summary>
    /// Get the current RX frequency from the rig (in Hz, ulong).
    /// </summary>
    public Func<ulong>? GetRXFrequency { get; set; }

    /// <summary>
    /// Get the TX frequency for band lookup (in Hz, ulong).
    /// </summary>
    public Func<ulong>? GetTXFrequency { get; set; }

    /// <summary>
    /// Get the current mode string from the rig (e.g., "CW", "USB").
    /// </summary>
    public Func<string?>? GetMode { get; set; }

    /// <summary>
    /// Get the current band name for a given frequency.
    /// </summary>
    public Func<ulong, string?>? GetBandName { get; set; }

    /// <summary>
    /// Format a frequency (ulong Hz) to a display string.
    /// </summary>
    public Func<ulong, string>? FormatFrequency { get; set; }

    /// <summary>
    /// Check if the radio is powered on and connected.
    /// </summary>
    public Func<bool>? IsRadioPowered { get; set; }

    /// <summary>
    /// Tune by one coarse (true) or fine (false) step, up (above zero) or
    /// down: the one Home tuning path, FreqOutHandlers.TuneByStep.
    /// </summary>
    public Action<bool, int>? TuneByStep { get; set; }

    /// <summary>
    /// Open the Ctrl+F box: the same box, reader and answer as Ctrl+F on
    /// Home (design 8).
    /// </summary>
    public Action? EnterFrequency { get; set; }

    /// <summary>
    /// The operator's two tuning steps, as they would be said ("Coarse 1
    /// kilohertz, fine 10 hertz"), for the read-only steps box.
    /// </summary>
    public Func<string?>? DescribeTuningSteps { get; set; }

    #endregion

    public RadioPaneControl()
    {
        InitializeComponent();
    }

    #region Public API

    /// <summary>
    /// Give keyboard focus to the first control in the RadioPane.
    /// Called by F6 pane-switching logic.
    /// </summary>
    public void FocusFirst()
    {
        FreqBox.Focus();
        Keyboard.Focus(FreqBox);
    }

    /// <summary>
    /// Refresh the display from the current radio state.
    /// Call this when entering Logging Mode, after tuning, or from poll timer.
    /// </summary>
    public void UpdateFromRadio()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(UpdateFromRadio);
            return;
        }

        if (IsRadioPowered == null || !IsRadioPowered())
        {
            FreqBox.Text = "No radio";
            AutomationProperties.SetName(FreqBox, "Radio pane, Frequency: no radio connected");
            ModeBox.Text = "---";
            AutomationProperties.SetName(ModeBox, "Mode: none");
            BandBox.Text = "---";
            AutomationProperties.SetName(BandBox, "Band: none");
            TuneStepBox.Text = "---";
            AutomationProperties.SetName(TuneStepBox, "Tuning steps: none");
            StatusLabel.Text = "Connect a radio first";
            return;
        }

        // Frequency
        if (GetRXFrequency != null)
        {
            var rxFreq = GetRXFrequency();
            var freqText = FormatFrequency != null
                ? FormatFrequency(rxFreq)
                : (rxFreq / 1_000_000.0).ToString("F6");
            FreqBox.Text = freqText + " MHz";
            AutomationProperties.SetName(FreqBox, "Radio pane, Frequency " + freqText + " megahertz");
        }

        // Mode
        var modeText = GetMode?.Invoke()?.ToUpperInvariant() ?? "";
        ModeBox.Text = !string.IsNullOrEmpty(modeText) ? modeText : "---";
        AutomationProperties.SetName(ModeBox, "Mode " + (!string.IsNullOrEmpty(modeText) ? modeText : "none"));

        // Band
        var bandText = "---";
        if (GetTXFrequency != null && GetBandName != null)
        {
            var txFreq = GetTXFrequency();
            bandText = GetBandName(txFreq) ?? "---";
        }
        BandBox.Text = bandText;
        AutomationProperties.SetName(BandBox, "Band " + (bandText != "---" ? bandText : "none"));

        // The operator's two steps, read-only: they change where they
        // change everywhere (design 11).
        var steps = DescribeTuningSteps?.Invoke() ?? "---";
        TuneStepBox.Text = steps;
        AutomationProperties.SetName(TuneStepBox, steps);

        StatusLabel.Text = KeysHint();
    }

    /// <summary>The pane's key hint, from the lexicon. DRAFT words (#1429 step 6).</summary>
    internal static string KeysHint() => Radios.Lexicon.Get("logging.radio_pane.keys");

    /// <summary>
    /// Clear delegate references on disconnect.
    /// </summary>
    public void Cleanup()
    {
        GetRXFrequency = null;
        GetTXFrequency = null;
        GetMode = null;
        GetBandName = null;
        FormatFrequency = null;
        IsRadioPowered = null;
        TuneByStep = null;
        EnterFrequency = null;
        DescribeTuningSteps = null;
    }

    #endregion

    #region Keyboard Handlers

    /// <summary>
    /// The pane's keys: the two tuning chords and Ctrl+F (design 11). Plain
    /// arrows are left to the focused read-only box.
    /// </summary>
    private void RadioPane_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsRadioPowered == null || !IsRadioPowered())
            return;
        if (!HandlePaneKey(e.Key, Keyboard.Modifiers)) return;
        UpdateFromRadio();
        e.Handled = true;
    }

    /// <summary>
    /// One pane key: true when the pane took it. Ctrl+Up and Ctrl+Down tune by
    /// the coarse step, Shift+Up and Shift+Down by the fine step, Ctrl+F opens
    /// the Ctrl+F box. Everything else, plain arrows included, is not the
    /// pane's.
    /// </summary>
    internal bool HandlePaneKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control && key == Key.F)
        {
            EnterFrequency?.Invoke();
            return true;
        }
        if (key != Key.Up && key != Key.Down) return false;
        int direction = key == Key.Up ? 1 : -1;
        if (modifiers == ModifierKeys.Control) TuneByStep?.Invoke(true, direction);
        else if (modifiers == ModifierKeys.Shift) TuneByStep?.Invoke(false, direction);
        else return false;
        return true;
    }

    #endregion
}
