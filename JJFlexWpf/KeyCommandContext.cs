using System;
using System.Windows.Forms;
using Radios;

namespace JJFlexWpf;

/// <summary>
/// Context interface that provides access to VB globals for the C# KeyCommands class.
/// Each delegate wraps a VB global or method so KeyCommands has no direct VB dependency.
/// Wired up in ApplicationEvents.vb at startup.
/// Sprint 24 Phase 2.
/// </summary>
public class KeyCommandContext
{
    // ── Radio state ──
    public Func<FlexBase?> GetRigControl { get; init; } = () => null;
    public Func<bool> GetPower { get; init; } = () => false;

    // ── UI mode ──
    /// <summary>
    /// Returns the current UI mode as an integer matching
    /// <see cref="MainWindow.UIMode"/>: 0 = the radio keys, 2 = Logging.
    /// (1 was Modern tuning, and 0 Classic, until #1430 removed the tuning
    /// modes; 1 is not reused.)
    /// </summary>
    public Func<int> GetActiveUIMode { get; init; } = () => 0;

    /// <summary>
    /// The retired tuning mode ("Classic" or "Modern") the operator's own
    /// settings last recorded, or null when it cannot be read. Asked only
    /// while loading a key map that still carries rows saved under those
    /// modes, to choose between two rows they used to keep apart (#1430).
    /// </summary>
    public Func<string?> GetRetiredTuningMode { get; init; } = () => null;

    // ── WPF MainWindow ──
    public Func<MainWindow?> GetMainWindow { get; init; } = () => null;

    // ── Speech and tracing ──
    public Action<string> Trace { get; init; } = _ => { };

    // ── Scan state ──
    public Func<bool> GetScanRunning { get; init; } = () => false;
    public Action StopScan { get; init; } = () => { };
    public Action BeginScan { get; init; } = () => { };
    public Action ResumeScan { get; init; } = () => { };
    public Action<string> UseSavedScan { get; init; } = _ => { };
    public Action MemoryScan { get; init; } = () => { };

    // ── Logging ──
    public Action<string?> BringUpLogForm { get; init; } = _ => { };
    public Action FinalizeLog { get; init; } = () => { };
    public Action SetLogDateTime { get; init; } = () => { };
    public Action GetLogFileName { get; init; } = () => { };
    public Action SearchLog { get; init; } = () => { };
    public Action LogStats { get; init; } = () => { };

    // ── CW text ──
    public Func<CWMessageItem[]> GetCWText { get; init; } = () => Array.Empty<CWMessageItem>();
    /// <summary>
    /// Hands CW text to the radio's keyer queue. True when it was queued;
    /// false when it was refused or there was nothing to send it to, so the
    /// caller neither shows the text as sent nor says "Sending" (#1364).
    /// </summary>
    public Func<string, bool> SendCW { get; init; } = _ => false;
    public Action<int, string, int, bool> WriteTextX { get; init; } = (_, _, _, _) => { };

    // ── Navigation / routing ──
    public Action DisplayFreq { get; init; } = () => { };
    public Action WriteFreq { get; init; } = () => { };
    public Action GotoReceive { get; init; } = () => { };
    public Action GotoSend { get; init; } = () => { };
    public Action GotoSendDirect { get; init; } = () => { };
    public Action StartPanning { get; init; } = () => { };
    public Action CycleContinuous { get; init; } = () => { };

    // ── Dialogs ──
    public Action DisplayMemory { get; init; } = () => { };
    public Action ShowMenus { get; init; } = () => { };
    public Action ShowReverseBeacon { get; init; } = () => { };
    public Action ShowDXCluster { get; init; } = () => { };
    public Action StationLookup { get; init; } = () => { };
    public Action GatherDebug { get; init; } = () => { };
    public Action ShowATUMemories { get; init; } = () => { };
    public Action RebootRadio { get; init; } = () => { };
    public Action ShowTXControls { get; init; } = () => { };
    public Action AudioSetup { get; init; } = () => { };
    public Action ShowLogCharacteristics { get; init; } = () => { };
    public Action LogOpenFullForm { get; init; } = () => { };

    // ── Audio ──
    public Action PCAudioToggle { get; init; } = () => { };
    public Func<string> AudioMenuString { get; init; } = () => "";
    public Func<string> SMeterMenuString { get; init; } = () => "";

    // ── Logging pane ──
    public Action LogPaneSwitch { get; init; } = () => { };

    // ── Config directory (for persistence) ──
    public Func<string?> GetConfigDirectory { get; init; } = () => null;

    // ── Key string formatter (from globals.vb KeyString) ──
    public Func<Keys, string> FormatKey { get; init; } = k => k.ToString();

    // ── Toggle1 (FlexKnob NextValue callback) ──
    public Action Toggle1 { get; init; } = () => { };

    // ── Cluster shutdown ──
    public Action ClusterShutdown { get; init; } = () => { };

    // ── CW decoded text display ──
    public Action<string> DisplayDecodedText { get; init; } = _ => { };
}
