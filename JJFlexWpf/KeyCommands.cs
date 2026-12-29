using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;
using JJTrace;
using Radios;

namespace JJFlexWpf;

// Quasi-modal "work mode" features (filter-edge grab, RIT/XIT scale-adjust,
// future siblings) should reach for JJFlexWpf.Modes.StickyAnnouncedMode rather
// than rolling their own enter/exit/timeout scaffolding. The helper bakes in
// the mode-enter / mode-exit earcons, the dispatcher-safe inactivity watchdog,
// and the IsActive / Exit lifecycle that screen-reader users expect to be
// uniform across the app. See its file header for usage rules.

/// <summary>
/// C# replacement for KeyCommands.vb.
/// Owns the key table, dictionaries, dispatch, leader key system, and config persistence.
/// Handler methods are wired via the KeyCommandContext delegate bag — no direct VB dependency.
/// Sprint 24 Phase 2 (skeleton), Phase 3 (handlers).
/// </summary>
public partial class KeyCommands
{
    // ── Context (provides access to VB globals via delegates) ──
    private readonly KeyCommandContext _context;

    // ── Leader key state (Ctrl+J → second key). No timeout — cancel with Escape only. ──
    private bool _leaderKeyActive;

    // ── Narrow stickiness after an unknown leader key (#303, Sprint 37). ──
    // The layer stays armed for H, Shift slash and Escape ONLY. Every other
    // key releases it and travels on untouched, exactly as if the layer had
    // already closed — which, before this, it had.
    //
    // Why the message needed it. "Unknown command. Press H for help." was
    // true one keystroke earlier: by the time it finished speaking the layer
    // had exited, so H did whatever H does in the scope the operator was now
    // standing in. Keeping the layer alive for the three keys that LEAD OUT
    // of it makes plain "H" correct again — which is why the fix makes the
    // sentence SHORTER, not longer.
    //
    // Why narrow and not general: a modal layer you did not ask to stay in is
    // a trap, and for a blind operator "am I still in the layer?" is invisible
    // unless something says so. Two of these keys open help and the third
    // cancels, so there is no way to be held.
    private bool _leaderHelpArmed;

    // The chord a near miss named, which the armed layer also accepts (#693,
    // ruled by Noel 2026-10-06 under #695): "the forgiving move is not
    // execution, it is that the leader layer stays armed", so recovering from
    // a slip costs the one chord, not Ctrl+J and the chord. Honoured ONLY
    // while _leaderHelpArmed is true, and overwritten at every arming —
    // Keys.None after an unknown key — so a stale value can never fire.
    private Keys _leaderNearMissChord;
    // The second chord a near miss named, when a bare letter has both a Ctrl
    // and an Alt chord (#835 fix round, 2026-10-28 21:25); Keys.None otherwise.
    // Set and cleared with _leaderNearMissChord, everywhere it is.
    private Keys _leaderNearMissSecondChord;

    // True only while a system-wide JJ key chord pressed with another program
    // focused is being dispatched (#1429 step 7): the jump to Home refuses then.
    private bool _leaderFromOutside;

    // ── Value sub-layer state (Sprint 37 Track C, #305 — pan was the first
    // consumer, #304; Sprint 44 Track I put the audio layer (#514) and the
    // filter layer (#516) on it too, and retired the hand-rolled volume
    // mode that lived beside it). The ENGINE (Radios.ValueSubLayer) owns
    // the pattern's decisions — exits, cancel-restores, words-or-numbers
    // under verbosity, the coalesced move speech; this class only builds
    // definitions, routes keys to the live layer and wires the earcons.
    // Null when no layer is live. ──
    private Radios.ValueSubLayer? _liveLayer;

    /// <summary>
    /// The window the live layer opened in, null for Home. Every assignment to
    /// <see cref="_valueLayer"/> stamps it, so no site that opens a layer can
    /// forget. See <see cref="LetGoOfLayerOutsideItsWindow"/>.
    /// </summary>
    private object? _liveLayerWindow;

    private Radios.ValueSubLayer? _valueLayer
    {
        get => _liveLayer;
        set
        {
            _liveLayer = value;
            _liveLayerWindow = value == null ? null : LayerWindowProbe();
        }
    }

    /// <summary>
    /// Which of our windows holds the keyboard right now, null for Home, which
    /// is hosted in the shell and so sits in no WPF window. A field so the
    /// window-free tests can name a window without building one.
    /// </summary>
    internal Func<object?> LayerWindowProbe { get; set; } = FocusedWpfWindow;

    /// <summary>
    /// The focused element the tuning chords' yield asks about (#703). A
    /// field, like <see cref="LayerWindowProbe"/>, so the window-free tests
    /// can name a focused control without a window to focus it in.
    /// </summary>
    internal Func<System.Windows.DependencyObject?> TuningFocusProbe { get; set; } = TuningChordYield.FocusedNow;

    private static object? FocusedWpfWindow()
    {
        // The input manager refuses a thread that is not STA, and the routing
        // tests run on one: no window can hold the keyboard there anyway.
        if (System.Threading.Thread.CurrentThread.GetApartmentState() != System.Threading.ApartmentState.STA)
            return null;
        try
        {
            return System.Windows.Input.Keyboard.FocusedElement is System.Windows.DependencyObject focused
                ? System.Windows.Window.GetWindow(focused)
                : null;
        }
        catch (Exception ex)
        {
            JJTrace.Tracing.TraceLine("KeyCommands: could not read the focused window: " + ex.Message,
                                      System.Diagnostics.TraceLevel.Warning);
            return null;
        }
    }

    /// <summary>
    /// The live value layer, or null — for the window-free routing tests
    /// (#778), which drive <see cref="DoCommand(Keys, bool)"/> and must be
    /// able to say whether a key left the layer or acted with it still open.
    /// Read-only on purpose: nothing outside this class opens or closes one.
    /// </summary>
    internal Radios.ValueSubLayer? LiveValueLayer => _valueLayer;

    // ── Command ID tracking — handlers can read this to know which command triggered them. ──
    public CommandValues CommandId { get; set; }

    // ── ADIF pseudotags (used by log field entries in the key table) ──
    public const string IADIF_Logform = "$LOGFORM";
    public const string IADIF_Logwrite = "$LOGWRITE";
    public const string IADIF_Logfile = "$LOGFILE";
    public const string IADIF_LogNewEntry = "$LOGNEWENTRY";
    public const string IADIF_Logsearch = "$LOGSEARCH";

    // ── Config version — increment when keybindings are reshuffled ──
    // v5 = Sprint 23: unified hotkey dispatch, expander keys, scope cleanup
    // v6 = 4.3: the direct mode keys leave plain Alt (#362, _movedDefaults)
    private const int KeyConfigVersion = 6;

    // ────────────────────────────────────────────────────────────────
    //  Key Table — one entry per bindable action
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Master key table. It's in logical order, not CommandValues order.
    /// </summary>
    public KeyTableEntry[] KeyTable = null!; // Initialized in BuildKeyTable()

    /// <summary>
    /// Build the key table. Called from constructors after _context is set.
    /// Separated from field initializer because handlers reference _context.
    /// </summary>
    private void BuildKeyTable()
    {
        KeyTable = new KeyTableEntry[]
        {
            // ── Help ──
            new(CommandValues.ShowHelp, ShowHelpHandler,
                "Show keys help", null, FunctionGroups.Help, KeyScope.Global)
                { Keywords = new[] { "help", "keys", "hotkeys", "shortcuts", "keyboard" }, ShortActionLabel = "show keys help" },
            new(CommandValues.ShowContextHelp, KeyTypes.Command, ShowContextHelpHandler,
                "Open help file", "Help file", false, FunctionGroups.Help, KeyScope.Global)
                { Keywords = new[] { "help", "file", "chm", "documentation", "manual", "f1" }, ShortActionLabel = "open help file" },
            new(CommandValues.SpeakContextHelp, KeyTypes.Command, SpeakContextHelpHandler,
                "Explain the focused control", "Explain this", false, FunctionGroups.Help, KeyScope.Global)
                { Keywords = new[] { "help", "explain", "context", "what", "this", "describe", "detail" }, ShortActionLabel = "explain this control" },

            // ── Routing / Scan ──
            new(CommandValues.ShowFreq, DisplayFreqHandler,
                "Go to Home", null, FunctionGroups.RoutingScan, KeyScope.Radio)
                { Keywords = new[] { "home", "frequency", "focus", "display", "tune", "tuning" }, ShortActionLabel = "go to home" },
            new(CommandValues.ResumeTheScan, ResumeScanHandler,
                "Resume the scan.", "resume scan", FunctionGroups.Scan, KeyScope.Radio)
                { Keywords = new[] { "scan", "resume", "continue", "scanning" }, ShortActionLabel = "resume scan" },
            new(CommandValues.ShowReceived, GotoReceiveHandler,
                "goto the received text window", null, FunctionGroups.Routing, KeyScope.Radio)
                { Keywords = new[] { "receive", "text", "window", "cw", "morse", "focus" }, ShortActionLabel = "go to received text" },
            new(CommandValues.ShowSend, GotoSendHandler,
                "go to the send text window", null, FunctionGroups.Routing, KeyScope.Radio)
                { Keywords = new[] { "send", "text", "window", "cw", "morse", "focus" }, ShortActionLabel = "go to send text" },
            new(CommandValues.ShowSendDirect, GotoSendDirectHandler,
                "go to the send text window and send direct from keyboard", null, FunctionGroups.Routing, KeyScope.Radio)
                { Keywords = new[] { "send", "direct", "keyboard", "cw", "morse", "type" }, ShortActionLabel = "send direct from keyboard" },

            // ── General ──
            new(CommandValues.SmeterDBM, KeyTypes.Command, SmeterDisplayHandler,
                "Display SMeter in DBM or S-units", _context.SMeterMenuString, false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "s meter", "signal", "strength", "dbm", "s-units", "units",
                                     "unit", "meter", "toggle", "switch", "change" },
                  ShortActionLabel = "switch S meter units" },
            new(CommandValues.ReadSMeter, ReadSMeterHandler,
                "Read the S-meter value aloud", null, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "s meter", "signal", "strength", "read", "speak", "announce" }, ShortActionLabel = "read S meter" },

            // ── Audio / Meter ──
            new(CommandValues.ToggleMeterTones, ToggleMeterTonesHandler,
                "Toggle meter sonification tones", null, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "meter", "tone", "sonification", "audio", "pitch", "toggle" }, ShortActionLabel = "toggle meter tones" },
            new(CommandValues.CycleMeterPreset, CycleMeterPresetHandler,
                "Cycle meter tone preset (RX, TX, Full Monitor)", null, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "meter", "preset", "cycle", "rx", "tx", "monitor" }, ShortActionLabel = "cycle meter preset" },
            new(CommandValues.SpeakMeters, SpeakMetersHandler,
                "Speak current meter values", null, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "meter", "speak", "read", "alc", "swr", "power", "signal" }, ShortActionLabel = "speak meter values" },

            // ── CW ──
            new(CommandValues.StopCW, KeyTypes.Command, StopCWHandler,
                "Stop sending CW", "cw stop", true, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "cw", "morse", "stop", "abort", "sending" }, ShortActionLabel = "stop sending C W" },

            // ── Frequency / Memory ──
            // SetFreq opts in to RunsWithoutRadio: the freq-input dialog still
            // works without a connected radio (cqtest easter egg, calibration
            // reference entry, just-typing-a-frequency-to-remember). The handler
            // speaks an apply-time error if the user tries to actually tune.
            new(CommandValues.SetFreq, WriteFreqHandler,
                "Enter frequency", "frequency", FunctionGroups.General, KeyScope.Radio)
                {
                    Keywords = new[] { "frequency", "enter", "type", "tune", "tuning", "dial" },
                    RunsWithoutRadio = true,
                    ShortActionLabel = "enter frequency",
                },
            // ShowMemory opts in to RunsWithoutRadio: the dialog is a viewer.
            // Handler speaks an action-aware no-radio message when there's no
            // memory data to show, so the keystroke isn't silent.
            new(CommandValues.ShowMemory, DisplayMemoryHandler,
                "Bring up the memory dialogue", "memories", FunctionGroups.Dialog, KeyScope.Radio)
                {
                    Keywords = new[] { "memory", "memories", "store", "recall", "save", "channel" },
                    RunsWithoutRadio = true,
                    ShortActionLabel = "show memories",
                },
            new(CommandValues.CycleContinuous, CycleContinuousHandler,
                "Toggle continuous frequency display", null, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "continuous", "frequency", "display", "toggle" }, ShortActionLabel = "toggle continuous frequency" },

            // ── Logging ──
            new(CommandValues.LogDateTime, SetLogDateTimeHandler,
                "Set log date/time", "log date/time", "QSO_DATE", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "date", "time", "contact", "logging" }, ShortActionLabel = "log date and time" },
            new(CommandValues.LogFinalize, FinalizeLogHandler,
                "Write log entry", "log write", IADIF_Logwrite, KeyTypes.Command, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "write", "save", "entry", "contact", "finalize", "logging" }, ShortActionLabel = "save log entry" },
            new(CommandValues.LogFileName, GetLogFileNameHandler,
                "Enter log file name", "log file name", IADIF_Logfile, KeyTypes.Command, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "file", "name", "logging" }, ShortActionLabel = "set log file name" },
            new(CommandValues.LogMode, BringUpLogFormHandler,
                "Log the mode", "log mode", "MODE", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "mode", "contact", "logging" }, ShortActionLabel = "log mode" },
            new(CommandValues.LogCall, BringUpLogFormHandler,
                "Log callsign", "log call", "CALL", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "call", "callsign", "contact", "logging" }, ShortActionLabel = "log callsign" },
            new(CommandValues.LogHisRST, BringUpLogFormHandler,
                "Log his RST", "log his RST", "RST_SENT", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "rst", "signal", "report", "his", "contact", "logging" }, ShortActionLabel = "log his signal report" },
            new(CommandValues.LogMyRST, BringUpLogFormHandler,
                "Log my RST", "log my RST", "RST_RCVD", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "rst", "signal", "report", "my", "contact", "logging" }, ShortActionLabel = "log my signal report" },
            new(CommandValues.LogQTH, BringUpLogFormHandler,
                "Log QTH", "log QTH", "QTH", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "qth", "location", "contact", "logging" }, ShortActionLabel = "log location" },
            new(CommandValues.LogState, BringUpLogFormHandler,
                "Log state/province", "log state", "STATE", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "state", "province", "contact", "logging" }, ShortActionLabel = "log state" },
            new(CommandValues.LogGrid, BringUpLogFormHandler,
                "Log Grid square", "log Grid", "GRIDSQUARE", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "grid", "square", "locator", "contact", "logging" }, ShortActionLabel = "log grid square" },
            new(CommandValues.LogHandle, BringUpLogFormHandler,
                "Log name", "log name", "NAME", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "name", "handle", "operator", "contact", "logging" }, ShortActionLabel = "log name" },
            new(CommandValues.LogRig, BringUpLogFormHandler,
                "Log rig", "log rig", "RIG", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "rig", "radio", "contact", "logging" }, ShortActionLabel = "log rig" },
            new(CommandValues.LogAnt, BringUpLogFormHandler,
                "Log antenna", "log antenna", "ANTENNA", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "antenna", "contact", "logging" }, ShortActionLabel = "log antenna" },
            new(CommandValues.LogComments, BringUpLogFormHandler,
                "Log comments", "log comments", "COMMENT", KeyTypes.Log, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "comments", "notes", "contact", "logging" }, ShortActionLabel = "log comments" },
            new(CommandValues.NewLogEntry, BringUpLogFormHandler,
                "New log entry", "new log entry", IADIF_LogNewEntry, KeyTypes.Command, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "new", "entry", "contact", "logging" }, ShortActionLabel = "start new log entry" },
            new(CommandValues.SearchLog, SearchLogHandler,
                "Find a log entry", "log search", IADIF_Logsearch, KeyTypes.Command, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "search", "find", "contact", "logging" }, ShortActionLabel = "search log" },

            // ── Navigation / Panning ──
            new(CommandValues.DoPanning, StartPanningHandler,
                "Focus to panning", "panning", FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "pan", "panning", "stereo", "audio", "balance" }, ShortActionLabel = "go to panning" },

            // ── Scan ──
            new(CommandValues.StartScan, BeginScanHandler,
                "Start/stop scan", "start scan", FunctionGroups.Scan, KeyScope.Radio)
                { Keywords = new[] { "scan", "start", "stop", "search", "scanning" }, ShortActionLabel = "start scan" },
            new(CommandValues.SavedScan, UseSavedScanHandler,
                "Use a saved scan", "saved scan", FunctionGroups.Scan, KeyScope.Radio)
                { Keywords = new[] { "scan", "saved", "preset", "scanning" }, ShortActionLabel = "use saved scan" },
            new(CommandValues.StopScan, StopScanHandler,
                "Stop the current scan", "stop scan", FunctionGroups.Scan, KeyScope.Radio)
                { Keywords = new[] { "scan", "stop", "halt", "scanning" }, ShortActionLabel = "stop scan" },
            new(CommandValues.MemoryScan, MemoryScanHandler,
                "Memory scan", "memory scan", FunctionGroups.Scan, KeyScope.Radio)
                { Keywords = new[] { "scan", "memory", "memories", "scanning", "channel" }, ShortActionLabel = "start memory scan" },

            // ── Dialogs ──
            new(CommandValues.ShowMenus, ShowMenusHandler,
                "Show the rig's menus.", "menus", FunctionGroups.Dialog, KeyScope.Radio)
                { Keywords = new[] { "menu", "menus", "rig", "radio", "settings" }, ShortActionLabel = "show radio menus" },

            // ── Audio volume ──
            new(CommandValues.AudioGainUp, KeyTypes.Command, AudioGainUpHandler,
                "Raise the active slice's audio gain by five points without a spoken reading.", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "volume", "audio gain", "five points" }, ShortActionLabel = "raise slice gain" },
            new(CommandValues.AudioGainDown, KeyTypes.Command, AudioGainDownHandler,
                "Lower the active slice's audio gain by five points without a spoken reading.", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "volume", "audio gain", "five points" }, ShortActionLabel = "lower slice gain" },
            // "On-radio" in these four is deliberate (Audio Arc Track A): they
            // move the radio's own jacks, which a PC-audio operator cannot
            // hear — the label is the fix for a very real confusion.
            new(CommandValues.HeadphonesUp, KeyTypes.Command, HeadphonesUpHandler,
                "Raise the on-radio headphone volume (the radio's own jack).", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "headphones", "volume", "audio", "louder", "gain", "on-radio", "jack" }, ShortActionLabel = "raise on-radio headphone volume" },
            new(CommandValues.HeadphonesDown, KeyTypes.Command, HeadphonesDownHandler,
                "Lower the on-radio headphone volume (the radio's own jack).", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "headphones", "volume", "audio", "quieter", "gain", "on-radio", "jack" }, ShortActionLabel = "lower on-radio headphone volume" },
            new(CommandValues.LineoutUp, KeyTypes.Command, LineoutUpHandler,
                "Raise the on-radio line out volume (the radio's own jacks).", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "lineout", "volume", "audio", "gain", "output", "on-radio", "jack" }, ShortActionLabel = "raise on-radio line out" },
            new(CommandValues.LineoutDown, KeyTypes.Command, LineoutDownHandler,
                "Lower the on-radio line out volume (the radio's own jacks).", string.Empty, true, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "lineout", "volume", "audio", "gain", "output", "on-radio", "jack" }, ShortActionLabel = "lower on-radio line out" },

            // ── CW / RIT / Beacon / Cluster ──
            new(CommandValues.CWZeroBeat, KeyTypes.Command, ZerobeatHandler,
                "Zerobeat CW signal.", "Zerobeat CW signal", true, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "cw", "morse", "zerobeat", "zero beat", "tune" }, ShortActionLabel = "zero beat C W signal" },
            new(CommandValues.ClearRIT, KeyTypes.Command, ClearRitHandler,
                "Clear RIT.", "Clear Rit", true, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "rit", "clear", "offset", "receive", "incremental" }, ShortActionLabel = "clear RIT" },
            new(CommandValues.ReverseBeacon, KeyTypes.Command, ReverseBeaconHandler,
                "Bring up a reverse beacon site for a call.", "Reverse Beacon", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "beacon", "reverse", "spots", "dx", "rbn" }, ShortActionLabel = "look up reverse beacon" },
            new(CommandValues.ArCluster, KeyTypes.Command, DXClusterHandler,
                "Bring up the DX spotting cluster.", "DX cluster", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "cluster", "dx", "spots", "spotting" }, ShortActionLabel = "open D X cluster" },

            // ── Logging (continued) ──
            new(CommandValues.LogStats, KeyTypes.Command, LogStatsHandler,
                "Show log statistics", "Show log statistics", false, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "statistics", "stats", "contact", "count", "logging" }, ShortActionLabel = "show log statistics" },

            // ── Audio features ──
            new(CommandValues.RemoteAudio, KeyTypes.Command, PCAudioHandler,
                "PC audio on/off", _context.AudioMenuString, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "audio", "remote", "pc", "mute", "unmute", "on", "off" }, ShortActionLabel = "toggle P C audio" },
            // QB Track B, 2026-08-07: retargeted at the rebuilt one-page picker.
            // Keywords keep every old term so existing habits still find it, and
            // add the words for what it now also covers — someone searching
            // "where do I set my microphone" should land here rather than
            // nowhere. Binding is unchanged (none by default).
            new(CommandValues.AudioSetup, KeyTypes.Command, AudioSetupHandler,
                "Audio devices", "Audio Devices", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "audio", "device", "devices", "setup", "settings", "configure",
                                     "preferences", "sound", "soundcard", "microphone", "mic", "speaker",
                                     "headphone", "playback", "output", "input", "alert" },
                  ShortActionLabel = "choose audio devices" },

            // ── Lookups / Debug / ATU / Reboot / TX ──
            new(CommandValues.StationLookup, KeyTypes.Command, StationLookupHandler,
                "Station lookup", "Station lookup", false, FunctionGroups.Logging, KeyScope.Global)
                { Keywords = new[] { "station", "lookup", "callsign", "qrz", "search" }, ShortActionLabel = "look up station" },
            new(CommandValues.GatherDebug, KeyTypes.Command, GatherDebugHandler,
                "Collect debug info", "Collect debug info", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "debug", "info", "diagnostic", "troubleshoot" }, ShortActionLabel = "collect debug info" },
            new(CommandValues.ATUMemories, KeyTypes.Command, ATUMemoriesHandler,
                "Tuner memories", "Tuner memories", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tuner", "atu", "antenna", "memories", "tune" }, ShortActionLabel = "open ATU memories" },
            new(CommandValues.Reboot, KeyTypes.Command, RebootHandler,
                "Reboot the radio", "Reboot the radio", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "reboot", "restart", "radio", "reset" }, ShortActionLabel = "reboot radio" },
            new(CommandValues.TXControls, KeyTypes.Command, TXControlsHandler,
                "Transmit controls", "Transmit controls", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "transmit", "tx", "power", "controls", "watts", "ptt" }, ShortActionLabel = "open transmit controls" },

            // ── Logging-only actions ──
            new(CommandValues.LogPaneSwitchF6, KeyTypes.Command, LogPaneSwitchHandler,
                "Switch between radio and log panes", "Switch panes", false, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "pane", "switch", "focus", "logging" }, ShortActionLabel = "switch log pane" },
            new(CommandValues.LogCharacteristicsDialog, KeyTypes.Command, LogCharacteristicsHandler,
                "Open log characteristics dialog", "Log characteristics", false, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "characteristics", "settings", "configure", "logging" }, ShortActionLabel = "open log settings" },
            new(CommandValues.LogOpenFullForm, KeyTypes.Command, LogOpenFullFormHandler,
                "Open full log entry form", "Full log form", false, FunctionGroups.Logging, KeyScope.Logging)
                { Keywords = new[] { "log", "full", "form", "entry", "logging" }, ShortActionLabel = "open full log form" },

            // ── Context help / Status ──
            new(CommandValues.ContextHelp, KeyTypes.Command, ContextHelpHandler,
                "Context-aware command finder", "Command finder", false, FunctionGroups.Help, KeyScope.Global)
                { Keywords = new[] { "help", "context", "command", "finder", "search", "keys" }, ShortActionLabel = "open command finder" },
            new(CommandValues.SpeakStatus, KeyTypes.Command, SpeakStatusHandler,
                "Speak radio status summary", "Speak status", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "status", "speak", "info", "radio", "summary" }, ShortActionLabel = "speak radio status" },
            new(CommandValues.ShowStatusDialog, KeyTypes.Command, ShowStatusDialogHandler,
                "Show radio status dialog", "Status dialog", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "status", "dialog", "info", "radio", "show" }, ShortActionLabel = "show status dialog" },
            new(CommandValues.SpeakTxStatus, KeyTypes.Command, SpeakTxStatusHandler,
                "Speak transmit status and time remaining", "Transmit status", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "transmit", "ptt", "push to talk", "status", "tx", "time" }, ShortActionLabel = "speak transmit status" },
            // #617. Global scope and no radio required: the whole point is
            // that it opens when there is no radio and when the radio is
            // disconnected, which is when somebody goes looking for a warning
            // they think they missed. Keywords lean on the words an operator
            // would actually type after missing something — "missed", "again",
            // "queue", "backlog" — rather than on the design's vocabulary.
            new(CommandValues.ShowUndeliveredDetails, KeyTypes.Command, ShowUndeliveredDetailsHandler,
                "Show details that were not delivered", "Undelivered details", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "undelivered", "missed", "again", "queue", "backlog", "history", "warning", "detail", "pending" }, ShortActionLabel = "show undelivered details" },

            // ── Band jumps ──
            new(CommandValues.BandJump160, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m160),
                "Jump to 160 meter band", "160m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "160", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 160 meters" },
            new(CommandValues.BandJump80, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m80),
                "Jump to 80 meter band", "80m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "80", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 80 meters" },
            new(CommandValues.BandJump60, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m60),
                "Jump to 60 meter band", "60m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "60", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 60 meters" },
            new(CommandValues.BandJump40, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m40),
                "Jump to 40 meter band", "40m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "40", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 40 meters" },
            new(CommandValues.BandJump30, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m30),
                "Jump to 30 meter band", "30m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "30", "meter", "jump", "frequency", "warc" }, ShortActionLabel = "jump to 30 meters" },
            new(CommandValues.BandJump20, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m20),
                "Jump to 20 meter band", "20m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "20", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 20 meters" },
            new(CommandValues.BandJump17, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m17),
                "Jump to 17 meter band", "17m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "17", "meter", "jump", "frequency", "warc" }, ShortActionLabel = "jump to 17 meters" },
            new(CommandValues.BandJump15, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m15),
                "Jump to 15 meter band", "15m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "15", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 15 meters" },
            new(CommandValues.BandJump12, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m12),
                "Jump to 12 meter band", "12m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "12", "meter", "jump", "frequency", "warc" }, ShortActionLabel = "jump to 12 meters" },
            new(CommandValues.BandJump10, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m10),
                "Jump to 10 meter band", "10m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "10", "meter", "jump", "frequency" }, ShortActionLabel = "jump to 10 meters" },
            new(CommandValues.BandJump6, KeyTypes.Command, () => _context.GetMainWindow()?.BandJump(HamBands.Bands.BandNames.m6),
                "Jump to 6 meter band", "6m", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "6", "meter", "jump", "frequency", "vhf" }, ShortActionLabel = "jump to 6 meters" },
            new(CommandValues.BandUp, KeyTypes.Command, () => _context.GetMainWindow()?.BandNavigate(1),
                "Next higher band", "Band up", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "up", "next", "higher", "navigate" }, ShortActionLabel = "change band" },
            new(CommandValues.BandDown, KeyTypes.Command, () => _context.GetMainWindow()?.BandNavigate(-1),
                "Next lower band", "Band down", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "band", "down", "previous", "lower", "navigate" }, ShortActionLabel = "change band" },

            // ── Tuning by your coarse and fine step (#703, #877) ──
            // The slice you are on, through the Home tuning path
            // (FreqOutHandlers.TuneByStep), so there is one tuning path, not
            // two. Bound across the main window on Control or Shift with Up or
            // Down (Noel, 2026-11-09 20:40, night question J4), except where
            // the arrows change the focused thing's own value: DoCommand asks
            // TuningChordYield before it runs these. RunsWithoutRadio so that
            // with no radio they say the slice row's own sentence, not
            // DoCommand's generic one. Descriptions and labels are DRAFT.
            new(CommandValues.TuneCoarseUp, KeyTypes.Command, () => TuneFromCommand(coarse: true, direction: 1),
                "Tune up by your coarse step", "Coarse tune up", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tune", "tuning", "coarse", "step", "up", "frequency", "vfo", "control up" }, ShortActionLabel = "tune", RunsWithoutRadio = true },
            new(CommandValues.TuneCoarseDown, KeyTypes.Command, () => TuneFromCommand(coarse: true, direction: -1),
                "Tune down by your coarse step", "Coarse tune down", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tune", "tuning", "coarse", "step", "down", "frequency", "vfo", "control down" }, ShortActionLabel = "tune", RunsWithoutRadio = true },
            new(CommandValues.TuneFineUp, KeyTypes.Command, () => TuneFromCommand(coarse: false, direction: 1),
                "Tune up by your fine step", "Fine tune up", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tune", "tuning", "fine", "step", "up", "frequency", "vfo", "shift up" }, ShortActionLabel = "tune", RunsWithoutRadio = true },
            new(CommandValues.TuneFineDown, KeyTypes.Command, () => TuneFromCommand(coarse: false, direction: -1),
                "Tune down by your fine step", "Fine tune down", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tune", "tuning", "fine", "step", "down", "frequency", "vfo", "shift down" }, ShortActionLabel = "tune", RunsWithoutRadio = true },

            // ── The active slice's volume and pan (#1377) ──
            // Noel, 2026-12-11 12:35 (volume) and 12:39 (pan): Ctrl+Shift
            // with the arrows, wherever the radio's keys work, whatever the
            // two slice-row arrow settings say (#517). Through the Slice
            // operations field's own code (FreqOutHandlers.StepActiveSliceVolume
            // and StepActiveSlicePan: AdjustGain and AdjustPan by
            // GainIncrement and PanIncrement), so the step and the spoken
            // value are the field's. DoCommand leaves the arrow chords to a
            // text box (TuningChordYield.Yields), so word selection is never
            // taken. RunsWithoutRadio for the same reason as the tuning four:
            // with no radio they say the slice row's own sentence. The audio
            // layer's V and P (Ctrl+J, A) stay the JJ key's road to both.
            new(CommandValues.SliceVolumeUp, KeyTypes.Command, () => SliceAudioFromCommand(volume: true, direction: 1),
                "Raise the active slice's volume by ten points.", "Slice volume up", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "volume", "slice volume", "louder", "up", "audio", "gain", "level", "slice", "ctrl shift up" }, ShortActionLabel = "raise slice volume", RunsWithoutRadio = true },
            new(CommandValues.SliceVolumeDown, KeyTypes.Command, () => SliceAudioFromCommand(volume: true, direction: -1),
                "Lower the active slice's volume by ten points.", "Slice volume down", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "volume", "slice volume", "quieter", "softer", "down", "audio", "gain", "level", "slice", "ctrl shift down" }, ShortActionLabel = "lower slice volume", RunsWithoutRadio = true },
            new(CommandValues.SlicePanLeft, KeyTypes.Command, () => SliceAudioFromCommand(volume: false, direction: -1),
                "Pan the active slice ten points to the left.", "Slice pan left", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "pan", "balance", "left", "slice pan", "stereo", "audio", "slice", "pan left", "ctrl shift left" }, ShortActionLabel = "pan the slice left", RunsWithoutRadio = true },
            new(CommandValues.SlicePanRight, KeyTypes.Command, () => SliceAudioFromCommand(volume: false, direction: 1),
                "Pan the active slice ten points to the right.", "Slice pan right", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "pan", "balance", "right", "slice pan", "stereo", "audio", "slice", "pan right", "ctrl shift right" }, ShortActionLabel = "pan the slice right", RunsWithoutRadio = true },

            // ── Mode switching ──
            new(CommandValues.ModeNext, KeyTypes.Command, () => _context.GetMainWindow()?.CycleMode(1),
                "Cycle to next mode", "Next mode", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "next", "cycle", "mode cycle setting", "usb", "lsb", "cw", "am", "fm", "digu", "digl" }, ShortActionLabel = "change mode" },
            new(CommandValues.ModePrev, KeyTypes.Command, () => _context.GetMainWindow()?.CycleMode(-1),
                "Cycle to previous mode", "Previous mode", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "previous", "back", "cycle", "usb", "lsb", "cw" }, ShortActionLabel = "change mode" },
            new(CommandValues.ModeUSB, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("USB"),
                "Switch to USB mode", "USB", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "usb", "upper", "sideband", "ssb", "phone" }, ShortActionLabel = "switch to USB" },
            new(CommandValues.ModeLSB, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("LSB"),
                "Switch to LSB mode", "LSB", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "lsb", "lower", "sideband", "ssb", "phone" }, ShortActionLabel = "switch to LSB" },
            new(CommandValues.ModeCW, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("CW"),
                "Switch to CW mode", "CW", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "cw", "morse", "code", "continuous wave" }, ShortActionLabel = "switch to CW" },
            new(CommandValues.ModeAM, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("AM"),
                "Switch to AM mode", "AM", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "am", "amplitude", "modulation", "broadcast" }, ShortActionLabel = "switch to A M" },
            new(CommandValues.ModeFM, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("FM"),
                "Switch to FM mode", "FM", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "fm", "frequency", "modulation", "repeater" }, ShortActionLabel = "switch to F M" },
            new(CommandValues.ModeDIGU, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("DIGU"),
                "Switch to digital USB", "DIGU", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "digu", "digital", "usb", "upper", "ft8", "rtty", "psk" }, ShortActionLabel = "switch to digital USB" },
            new(CommandValues.ModeDIGL, KeyTypes.Command, () => _context.GetMainWindow()?.SetMode("DIGL"),
                "Switch to digital LSB", "DIGL", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "mode", "digl", "digital", "lsb", "lower", "ft8", "rtty", "psk" }, ShortActionLabel = "switch to digital LSB" },

            // ── TX Filter ──
            new(CommandValues.TXFilterLowDown, KeyTypes.Command, TXFilterLowDownHandler,
                "Nudge TX filter low edge down", (string?)null, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "tx", "filter", "low", "down", "transmit", "sculpt" }, ShortActionLabel = "lower T X filter low edge" },
            new(CommandValues.TXFilterLowUp, KeyTypes.Command, TXFilterLowUpHandler,
                "Nudge TX filter low edge up", (string?)null, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "tx", "filter", "low", "up", "transmit", "sculpt" }, ShortActionLabel = "raise T X filter low edge" },
            new(CommandValues.TXFilterHighDown, KeyTypes.Command, TXFilterHighDownHandler,
                "Nudge TX filter high edge down", (string?)null, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "tx", "filter", "high", "down", "transmit", "sculpt" }, ShortActionLabel = "lower T X filter high edge" },
            new(CommandValues.TXFilterHighUp, KeyTypes.Command, TXFilterHighUpHandler,
                "Nudge TX filter high edge up", (string?)null, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "tx", "filter", "high", "up", "transmit", "sculpt" }, ShortActionLabel = "raise T X filter high edge" },
            new(CommandValues.SpeakTXFilter, KeyTypes.Command, SpeakTXFilterHandler,
                "Speak TX filter width", (string?)null, false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "tx", "filter", "width", "bandwidth", "speak", "transmit", "sculpt" }, ShortActionLabel = "speak T X filter" },

            // ── Dialog launchers ──
            new(CommandValues.OpenAudioWorkshop, KeyTypes.Command, OpenAudioWorkshopHandler,
                "Open Audio Workshop dialog", "Audio Workshop", false, FunctionGroups.Dialog, KeyScope.Global)
                { Keywords = new[] { "audio", "workshop", "tx", "transmit", "mic", "compander", "preset", "earcon" }, ShortActionLabel = "open audio workshop" },
            // Sprint 45 Track IJK (#566): the Operator alarms dialog as a COMMAND,
            // executable from the Command Finder and bindable in the Hotkey
            // Editor — the half of Noel's 2026-09-22 20:25 ruling ("we can
            // assign a command or the user can") that a Finder door row could
            // not meet. Unbound by default; the Tools menu is the road. The
            // keywords are the words an operator hunting a temperature or
            // voltage warning would try, carried over from the door it replaces.
            new(CommandValues.OpenOperatorAlarms, KeyTypes.Command, OpenOperatorAlarmsHandler,
                "Open Operator alarms - warn when a meter crosses a line you set, with PA temperature and supply voltage presets",
                "Operator alarms", false, FunctionGroups.Dialog, KeyScope.Global)
                { Keywords = new[] { "alarm", "alarms", "temperature", "pa", "patemp", "voltage", "volts", "supply",
                                     "threshold", "warning", "warn", "meter", "monitor", "hot", "overheat", "baseline" },
                  ShortActionLabel = "open operator alarms" },
            // Audio Check: "check my transmit audio" — opens Check your audio
            // (the Audio Workshop until #835) and starts the method shown,
            // keying through the PTT safety controller. Command Finder only, no
            // key binding (QB Track G).
            new(CommandValues.StartAudioCheck, KeyTypes.Command, StartAudioCheckHandler,
                "Check my transmit audio (Audio Check session)", "Audio Check", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "audio", "check", "monitor", "hear", "myself", "transmit", "tx", "test" }, ShortActionLabel = "start audio check" },

            // ── Tuning ──
            new(CommandValues.TuneToggle, KeyTypes.Command, TuneToggleHandler,
                "Toggle tune carrier on or off", "Tune carrier", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "tune", "carrier", "toggle", "cw", "manual" }, ShortActionLabel = "toggle tune" },
            new(CommandValues.ATUTune, KeyTypes.Command, ATUTuneHandler,
                "Request a tune cycle or carrier", "Start tune", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "atu", "tune", "antenna", "tuner", "auto", "match", "swr", "carrier" }, ShortActionLabel = "request a tune" },
            // Ctrl+M shows the panel and nothing else. It used to ALSO switch
            // meter tones on, which is why this once read "toggle meter tones"
            // — see #126. The tone switch is Toggle Meter Tones, on Ctrl+J
            // then T, and stays where it is.
            new(CommandValues.ToggleMeters, KeyTypes.Command, ToggleMetersHandler,
                "Show or hide the meters panel", "Meters Panel", false, FunctionGroups.General, KeyScope.Global)
                // "sonification" deliberately does NOT appear here. It is what
                // the TONES command does, and leaving it on the PANEL command
                // sent anyone searching for the sound to the settings screen —
                // re-blurring in Command Finder the exact split #126 made in
                // the key map.
                { Keywords = new[] { "meter", "meters", "panel", "show", "hide", "configure", "settings", "s-meter", "alc", "swr" }, ShortActionLabel = "show meters panel" },

            // ── 60m channels ──
            new(CommandValues.SixtyMeterChannelUp, KeyTypes.Command, () => _context.GetMainWindow()?.SixtyMeterChannelNavigate(1),
                "Next 60 meter channel", "60m Channel Up", false, FunctionGroups.Tuning, KeyScope.Radio)
                { Keywords = new[] { "60", "meter", "channel", "up", "next", "five", "navigate" }, ShortActionLabel = "next 60 meter channel" },
            new(CommandValues.SixtyMeterChannelDown, KeyTypes.Command, () => _context.GetMainWindow()?.SixtyMeterChannelNavigate(-1),
                "Previous 60 meter channel", "60m Channel Down", false, FunctionGroups.Tuning, KeyScope.Radio)
                { Keywords = new[] { "60", "meter", "channel", "down", "previous", "five", "navigate" }, ShortActionLabel = "previous 60 meter channel" },

            // ── ScreenFields expanders ──
            new(CommandValues.ToggleDspExpander, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleScreenFieldsCategory(0),
                "Toggle DSP expander in ScreenFields panel", "DSP Expander", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "dsp", "noise", "reduction", "expander", "screenfields", "panel", "blanker", "notch", "standard nr", "legacy nr", "rnnoise", "deepfilternet3", "nnr", "nr2", "nr4", "captured", "favourite", "preset" }, ShortActionLabel = "toggle D S P expander" },
            new(CommandValues.ToggleAudioExpander, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleScreenFieldsCategory(1),
                "Toggle Audio expander in ScreenFields panel", "Audio Expander", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "audio", "expander", "screenfields", "panel" }, ShortActionLabel = "toggle audio expander" },
            new(CommandValues.ToggleReceiverExpander, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleScreenFieldsCategory(2),
                "Toggle Receiver expander in ScreenFields panel", "Receiver Expander", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "receiver", "rx", "expander", "screenfields", "panel" }, ShortActionLabel = "toggle receiver expander" },
            new(CommandValues.ToggleTransmissionExpander, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleScreenFieldsCategory(3),
                "Toggle Transmission expander in ScreenFields panel", "Transmission Expander", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "transmission", "tx", "expander", "screenfields", "panel" }, ShortActionLabel = "toggle transmission expander" },
            new(CommandValues.ToggleAntennaExpander, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleScreenFieldsCategory(4),
                "Toggle Antenna expander in ScreenFields panel", "Antenna Expander", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "antenna", "ant", "expander", "screenfields", "panel" }, ShortActionLabel = "toggle antenna expander" },

            // Sprint 28 Phase 3.10 diagnostic — toggle BrailleStatusEngine on/off
            // for cursor routing investigation. When off, braille display naturally
            // reflects the focused control (FreqOut), allowing cursor routing to
            // reach DisplayBox's SelectionStart and fire SelectionChanged.
            new(CommandValues.ToggleBrailleStatus, KeyTypes.Command, () => _context.GetMainWindow()?.ToggleBrailleStatus(),
                "Toggle braille status line (diagnostic for cursor routing)", "Braille Status Toggle", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "braille", "status", "toggle", "cursor", "routing", "diagnostic" }, ShortActionLabel = "toggle braille status" },

            // ── Speak / Repeat ──
            new(CommandValues.SpeakFrequency, KeyTypes.Command, () => _context.GetMainWindow()?.SpeakFrequency(),
                "Speak current frequency and mode", "Speak Frequency", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "frequency", "freq", "speak", "readback" }, ShortActionLabel = "speak frequency" },
            // Sprint 32: the description and keywords follow Track H's rebuild
            // of this command from one stored string into a ten-deep history.
            // "Repeat the last spoken message" gave an operator no reason to
            // press it twice, which hid the entire new feature behind an
            // accurate-sounding sentence — the description-drift defect in its
            // purest form. Keywords gain the words someone would actually
            // search with once they know there is a history to walk.
            new(CommandValues.RepeatLastMessage, KeyTypes.Command, RepeatLastMessageHandler,
                "Repeat recent messages, pressing again for earlier ones", "Repeat Last Message", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "repeat", "last", "message", "messages", "speech", "again",
                                     "history", "recent", "earlier", "back", "previous", "missed",
                                     "said", "heard" },
                  ShortActionLabel = "repeat last message" },
            // Sprint 33 Track F (#153). The CW twin of the line above, and a
            // separate history on purpose: an operator running with speech off
            // and CW notifications on has CW to walk back through and no speech.
            new(CommandValues.RepeatLastCw, KeyTypes.Command, RepeatLastCwHandler,
                "Re-send recent CW notifications — press again for earlier ones", "Repeat Last CW", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "repeat", "cw", "morse", "last", "again", "history",
                                     "recent", "earlier", "back", "previous", "missed",
                                     "resend", "slice", "census", "code" },
                  ShortActionLabel = "repeat last CW" },
            // 2026-08-31 (#433). The other direction, on the ADJACENT key so the
            // pair reads left-to-right as back-then-forward. Overshooting used
            // to cost up to nine more presses to wrap round.
            new(CommandValues.RepeatNextMessage, KeyTypes.Command, RepeatNextMessageHandler,
                "Step forward through recent messages, toward the newest", "Repeat Next Message", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "repeat", "next", "forward", "newer", "message", "messages",
                                     "speech", "history", "recent", "later", "overshot",
                                     "ahead", "said", "heard" },
                  ShortActionLabel = "step forward through messages" },
            // 2026-08-31 (#433), Don's request by way of Noel. ONE generic copy
            // rather than a copy button on every report: a new report then gets
            // clipboard support for free, and nobody has to remember to add it.
            new(CommandValues.CopyRecentMessage, KeyTypes.Command, CopyRecentMessageHandler,
                "Copy what was just spoken to the clipboard", "Copy Spoken Message", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "copy", "clipboard", "paste", "spoken", "speech", "message",
                                     "report", "text", "log", "save", "share", "send",
                                     "transcript", "history" },
                  ShortActionLabel = "copy spoken message" },
            // Sprint 36 Track F (#269). "Which build are you on?" is the first
            // question of every tester conversation, and until now the only
            // answer was Help, About — a dialog you have to leave what you are
            // doing to open. The chord makes a report self-identifying.
            new(CommandValues.SpeakVersion, KeyTypes.Command, SpeakVersionHandler,
                "Speak the version and build date of this copy", "Speak Version", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "version", "build", "which", "number", "release", "debug",
                                     "nightly", "date", "built", "tester", "report", "identify",
                                     "about", "copy", "running", "installed", "update", "updated" },
                  ShortActionLabel = "speak version" },

            // ── Verbosity (Sprint 24 Phase 6) ──
            new(CommandValues.CycleVerbosity, KeyTypes.Command, CycleVerbosityHandler,
                "Cycle speech verbosity (Chatty/Terse/Off)", "Cycle Verbosity", false, FunctionGroups.Audio, KeyScope.Global)
                { Keywords = new[] { "verbosity", "speech", "level", "chatty", "terse", "off", "verbose" }, ShortActionLabel = "cycle verbosity" },
            new(CommandValues.ToggleMeterTonesGlobal, KeyTypes.Command, ToggleMeterTonesGlobalHandler,
                "Toggle meter tones on/off", "Toggle Meter Tones", false, FunctionGroups.Audio, KeyScope.Global)
                { Keywords = new[] { "meter", "tones", "toggle", "audio", "sonification" }, ShortActionLabel = "toggle meter tones globally" },

            // ── Slice (Sprint 24 Phase 8) ──
            new(CommandValues.MuteSlice, KeyTypes.Command, MuteSliceHandler,
                "Mute or unmute current slice", "Mute Slice", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "mute", "slice", "audio", "unmute", "silence" }, ShortActionLabel = "mute slice" },
            new(CommandValues.MuteAllSlices, KeyTypes.Command, MuteAllSlicesHandler,
                "Mute or unmute every slice at once", "Mute All Slices", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "mute", "all", "slices", "audio", "unmute", "silence", "fleet" }, ShortActionLabel = "mute all slices" },
            new(CommandValues.ReleaseAllExtraSlices, KeyTypes.Command, ReleaseAllExtraSlicesHandler,
                "Release every slice except the one you are on, back to one slice", "Release All Extra Slices", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "release", "all", "slices", "extra", "clean", "reset", "single" }, ShortActionLabel = "release extra slices" },

            // ── The recorder (#787, Tape Deck track 2) ──
            // Two controls, not one with a source choice (Noel, 2026-10-21
            // 11:00): the radio's per-slice recorder, acting on the ACTIVE
            // slice from a key, and the computer's record to file. Every
            // handler goes through RecorderControls, the door Home, the menus
            // and the Workshop also use. On the JJ key at Ctrl+R, Ctrl+P,
            // Ctrl+Shift+R and Ctrl+Shift+P; unbound flat, by design, until
            // Noel picks flat keys from the track's proposal.
            new(CommandValues.RecordActiveSlice, KeyTypes.Command, RecordActiveSliceHandler,
                "Start or stop the radio's recorder on the active slice", "Record Active Slice", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "record", "recording", "recorder", "slice", "active", "capture", "tape", "save", "listen", "back", "buddy", "radio", "f11" }, ShortActionLabel = "record active slice" },
            new(CommandValues.PlayActiveSlice, KeyTypes.Command, PlayActiveSliceHandler,
                "Start or stop playing the active slice's recording — through your speakers, or on the air while you transmit", "Play Active Slice", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "play", "playback", "replay", "recording", "recorder", "slice", "active", "listen", "back", "hear", "radio", "f11" }, ShortActionLabel = "play active slice" },
            new(CommandValues.RecordToFile, KeyTypes.Command, RecordToFileHandler,
                "Start or stop recording the radio's audio to a file on this computer", "Record to File", false, FunctionGroups.Audio, KeyScope.Global)
                { Keywords = new[] { "record", "recording", "file", "computer", "save", "conversation", "qso", "capture", "tape", "audio", "f11", "alt" }, ShortActionLabel = "record to file" },
            new(CommandValues.PlayFromComputer, KeyTypes.Command, PlayFromComputerHandler,
                "Start or stop playing your last computer recording — through your speakers, or on the air while you transmit", "Play from Computer", false, FunctionGroups.Audio, KeyScope.Global)
                { Keywords = new[] { "play", "playback", "replay", "recording", "file", "computer", "last", "listen", "back", "audio", "f11", "ctrl", "alt" }, ShortActionLabel = "play from computer" },
            // Tape Deck track 4: the recordings dialog, where those recordings
            // are listed, previewed, trimmed, saved as other formats, deleted
            // and pruned. A dialog, so the Dialog group; Global, because the
            // files are on this computer and need no radio.
            new(CommandValues.OpenRecordedQsos, KeyTypes.Command, OpenRecordedQsosHandler,
                "Open Recorded QSOs - your computer recordings, to play, trim, save as MP3 or another format, delete or prune",
                "Recorded QSOs", false, FunctionGroups.Dialog, KeyScope.Global)
                { Keywords = new[] { "recorded", "recordings", "recording", "qso", "qsos", "files", "file", "list", "browse",
                                     "manage", "play", "preview", "trim", "cut", "edit", "save", "as", "export", "convert",
                                     "mp3", "flac", "wav", "opus", "m4a", "delete", "prune", "clean", "recycle", "tape", "f11" },
                  ShortActionLabel = "open recorded QSOs" },
            // Unified takes (#864): Play takes, every take on this computer, of
            // every kind and from every radio. A window, so the Dialog group;
            // Global, because the takes are files and need no radio.
            new(CommandValues.OpenPlayTakes, KeyTypes.Command, OpenPlayTakesHandler,
                "Open Play takes - every take of your audio, to play, compare, read, note, rename its test, save a copy or delete",
                "Play takes", false, FunctionGroups.Dialog, KeyScope.Global)
                { Keywords = new[] { "takes", "take", "play takes", "compare takes", "recordings of my audio", "compare",
                                     "playback", "test", "series", "heard on the air", "radio recording", "looped back",
                                     "diagnostic", "listen", "back", "audio", "check" },
                  ShortActionLabel = "open play takes" },
            // Check your audio Track B (#835): the VOX send box. With it on and VOX
            // on, a voice message or a played recording keys the radio itself
            // and hands back to VOX. Home's Transmission group and Settings,
            // PTT, carry the same box; every door goes through
            // VoxSendBoxControl. Its JJ key chord is Ctrl+K, K for key (Noel,
            // 2026-10-27 20:49: "ctrl+k is fine").
            new(CommandValues.ToggleVoxSendBox, KeyTypes.Command, ToggleVoxSendBoxHandler,
                "Turn on or off whether sends key the radio when VOX is on",
                "Sends key the radio with VOX", false, FunctionGroups.Audio, KeyScope.Global)
                { Keywords = new[] { "vox", "send", "sends", "key", "keys", "keying", "ptt", "push", "talk", "transmit",
                                     "play", "recording", "message", "voice", "air", "dropout", "clip", "box" },
                  ShortActionLabel = "toggle sends key the radio with VOX" },

            // ── Former hard-wired meta-commands (QB Track H, 2026-08-07) ──
            // These lived as hard-wired chords in MainWindow_PreviewKeyDown,
            // invisible to the registry, the Command Finder, and the Keys
            // surface — and their chords silently shadowed registry bindings
            // (Ctrl+Shift+M ate MemoryScan; Ctrl+Shift+F ate SpeakFrequency
            // AND SearchLog-in-Logging). Registered here they are visible,
            // rebindable, and scope-checked like everything else.
            new(CommandValues.ToggleLoggingMode, KeyTypes.Command, ToggleLoggingModeHandler,
                "Enter or exit Logging mode", "Logging mode", false, FunctionGroups.General, KeyScope.Global)
                { Keywords = new[] { "logging", "log", "mode", "enter", "exit", "toggle" }, ShortActionLabel = "switch logging mode" },
            new(CommandValues.ToggleFreqReadout, KeyTypes.Command, ToggleFreqReadoutHandler,
                "Toggle frequency speech readout on or off", "Frequency readout", false, FunctionGroups.General, KeyScope.Radio)
                { Keywords = new[] { "frequency", "readout", "speech", "announce", "quiet", "toggle" }, ShortActionLabel = "toggle frequency readout" },
            new(CommandValues.SpeakRXFilter, KeyTypes.Command, SpeakRXFilterHandler,
                "Speak RX filter low, high, and width", "Speak RX filter", false, FunctionGroups.Audio, KeyScope.Radio)
                { Keywords = new[] { "rx", "filter", "width", "bandwidth", "speak", "receive" }, ShortActionLabel = "speak R X filter" },
        };
    }

    // ────────────────────────────────────────────────────────────────
    //  Handler Methods — Sprint 24 Phase 3
    //  Each handler wraps VB functionality via _context delegates
    //  or calls MainWindow/EarconPlayer/MeterToneEngine directly.
    // ────────────────────────────────────────────────────────────────

    #region Help Handlers

    private void ShowHelpHandler() => _context.GetMainWindow()?.DisplayHelp();
    private void ShowContextHelpHandler() => HelpLauncher.ShowHelp();

    /// <summary>
    /// The element the current key event ORIGINATED from, stashed by the
    /// dialog-window routing handlers for the duration of one dispatch.
    ///
    /// This closes the #91 focus-boundary question. The Ctrl+F1 binding is a
    /// WinForms Keys value, and "what has focus" has more than one answer
    /// across the WinForms/WPF boundary: Keyboard.FocusedElement is
    /// per-thread input state that can be null (focus on a WinForms surface)
    /// or stale in principle. The keystroke's own KeyEventArgs.OriginalSource
    /// is the one answer that cannot be wrong — it IS the element the key was
    /// delivered to. The dialog routing path has that event in hand and
    /// stashes it here; the main-window ProcessCmdKey path never sees a WPF
    /// event, so there Keyboard.FocusedElement remains the best available
    /// answer and stays as the fallback.
    ///
    /// FOR THE RECORD (2026-08-19, from the 2026-08-18 session traces): the
    /// boundary was never the live defect. The 21:08 traces show
    /// DispatchFromDialogWindow firing with Keyboard.FocusedElement correctly
    /// on a Settings TextBox and the walk running to the dialog root — the
    /// three "no extra explanation" reports were presses on a TextBox that
    /// genuinely carried no HelpText. The 21:41 session, never examined,
    /// shows the SAME build finding and speaking the radio-name box's text on
    /// the first walk step. The defect was coverage, not focus resolution.
    /// OriginalSource-first is kept anyway because it is immune to the
    /// staleness class by construction, not by luck.
    /// </summary>
    private static System.Windows.DependencyObject? _dispatchOriginalSource;

    /// <summary>
    /// Ctrl+F1: explain the control that has focus.
    ///
    /// Speaks the focused element's JJFlexHelp.Text — the on-demand
    /// explanation channel — with AutomationProperties.HelpText as a second
    /// source at each step, so a control carrying only a short focus-time
    /// hint still answers the key. See JJFlexHelp for why the custom property
    /// exists (the #91 defect: NVDA reads UIA HelpText aloud as the control's
    /// description on every focus change, so parking long explanations there
    /// silenced nothing).
    ///
    /// F1 keeps opening the help file, which is the Windows convention;
    /// Ctrl+F1 is the usual context-sensitive companion. Noel's steer: "usually
    /// f1 brings up help file, ctrl+f1 often will do context sensitive".
    ///
    /// Interrupts deliberately. This is a question the operator just asked, and
    /// the answer supersedes whatever was being said when they asked it.
    /// </summary>
    private void SpeakContextHelpHandler()
    {
        // Prefer the keystroke's own origin over Keyboard.FocusedElement —
        // see _dispatchOriginalSource for the boundary reasoning.
        var focused = _dispatchOriginalSource
                      ?? System.Windows.Input.Keyboard.FocusedElement
                         as System.Windows.DependencyObject;

        JJTrace.Tracing.TraceLine(
            "SpeakContextHelp: origin=" + (_dispatchOriginalSource?.GetType().FullName ?? "null")
            + " keyboardFocus=" + (System.Windows.Input.Keyboard.FocusedElement?.GetType().FullName ?? "null"),
            System.Diagnostics.TraceLevel.Info);

        // Walk up: focus often sits on an inner part (a ListBoxItem, a TextBox
        // inside a composite) while the explanation belongs to the control the
        // operator would say they are "on". JJFlexHelp owns the walk,
        // including the popup boundary a ComboBox dropdown introduces.
        string? help = JJFlexHelp.FindExplanation(
            focused,
            step => JJTrace.Tracing.TraceLine(
                "SpeakContextHelp: " + step, System.Diagnostics.TraceLevel.Info));

        if (!string.IsNullOrWhiteSpace(help))
        {
            Radios.ScreenReaderOutput.Speak(
                help, Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical);
            return;
        }

        // Say so rather than doing nothing. A key that is silent half the time
        // teaches the operator it is broken; a key that says "nothing here"
        // teaches them where the explanations are.
        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("help.context.none_here"),
            Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical);
    }

    #endregion

    #region Navigation / Routing Handlers

    private void DisplayFreqHandler()
    {
        // If scanning, pause first.
        if (_context.GetScanRunning())
            _context.StopScan();
        _context.DisplayFreq();
    }

    /// <summary>
    /// The JJ key's Home (#1429 step 7, design 6): F2's "Go to Home", from the
    /// JJ key. It refuses, out loud, where F2 does not reach: from another
    /// program (nothing in the system-wide key code brings our window to the
    /// front, and Windows often refuses a background program the foreground),
    /// from another of our windows (Home is behind it), and in Logging mode
    /// (Home's slice row is hidden there).
    /// </summary>
    /// <remarks>
    /// "Another of our windows" is not only a WPF one (the steps 6 to 8 repair
    /// round, repair 5): <see cref="LayerWindowProbe"/> sees only WPF windows,
    /// so the WinForms log entry form (<c>LogEntry.vb</c>, whose own key table
    /// subclasses this class) read as Home. <see cref="HostedAwayFromHome"/>
    /// asks the host instead: a key table that is not the main window's own,
    /// or any window of ours other than the main one holding the foreground.
    /// </remarks>
    private void LeaderGoHome()
    {
        string? refusal = null;
        string subject = Radios.Speech.SpeechSubject.HomeJumpRefusal;
        if (_leaderFromOutside)
        {
            refusal = "leader.home.needs_window";
            subject = Radios.Speech.SpeechSubject.SystemWideLeaderRefusal;
        }
        else if (LayerWindowProbe() != null || HostedAwayFromHome())
            refusal = "leader.home.close_window_first";
        else if (_context.GetActiveUIMode() == 2)
            refusal = "leader.home.not_in_logging";

        if (refusal != null)
        {
            _context.Trace("Leader:Home refused (" + refusal + ")");
            EarconPlayer.LeaderInvalidTone();
            // DRAFT PROSE (#1429 step 7): awaiting Codex and Noel.
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get(refusal),
                Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                subject: subject);
            return;
        }
        DisplayFreqHandler();
    }

    /// <summary>
    /// True when the key that reached this table came from a window other than
    /// Home's own (repair 5 of the steps 6 to 8 repair round). A field so the
    /// window-free tests can name a foreground window without one; the default
    /// is <see cref="HostedAwayFromHomeNow"/>.
    /// </summary>
    internal Func<bool> HostedAwayFromHome { get; set; }

    /// <summary>
    /// The host's answer. A key table other than the main window's own (the log
    /// entry form builds its own, from the main one's Log rows) is hosted in
    /// another window by construction. Otherwise, any window of this process
    /// other than the main window holding the foreground
    /// (<see cref="MainWindow.AnotherOwnWindowHasForeground"/>, the same test
    /// the focus-return callback uses). With no main window to ask, false: the
    /// main window's own table is the only one built without one.
    /// </summary>
    private bool HostedAwayFromHomeNow()
    {
        var main = _context.GetMainWindow();
        if (main == null) return false;
        if (main.KeyCommandsRef is KeyCommands home && !ReferenceEquals(home, this)) return true;
        try { return main.AnotherOwnWindowHasForeground(); }
        catch (Exception ex)
        {
            _context.Trace("Leader:Home foreground probe failed: " + ex.Message);
            return false;
        }
    }

    private void ResumeScanHandler() => _context.ResumeScan();
    private void GotoReceiveHandler() => _context.GotoReceive();
    private void GotoSendHandler() => _context.GotoSend();
    private void GotoSendDirectHandler() => _context.GotoSendDirect();
    private void WriteFreqHandler() => _context.WriteFreq();

    /// <summary>
    /// The frequency box, opened by the JJ key's Ctrl+F and by Ctrl+F from
    /// inside the tuning layer: one route, so the two cannot drift. It opens
    /// in whatever host the key came from, a dialog and Logging mode
    /// included, and the box takes the active window as its owner.
    /// </summary>
    private void OpenFrequencyBox()
    {
        if (_context.GetRigControl() == null) LeaderNoRadio();
        else _context.WriteFreq();
    }

    /// <summary>
    /// Is this the chord the registry binds to the frequency box (SetFreq)?
    /// Read from the rows themselves, NOT through <see cref="Lookup(Keys)"/>,
    /// whose mode filter hides the Radio-scope row in Logging mode (repair 3).
    /// A key table of the log entry window's kind copies only a few rows and
    /// has no SetFreq of its own, so the main window's table, the operator's
    /// own map, answers for it.
    /// </summary>
    private bool IsFrequencyBoxChord(Keys k) => LayerBinding(k, CommandValues.SetFreq);

    private bool LayerBinding(Keys k, CommandValues id) =>
        BindsCommand(this, k, id) ||
        (_globalRoutingOwner is { } main && !ReferenceEquals(main, this) && BindsCommand(main, k, id));

    // Never invoke the toggle from a layer. This door can only stop our own Tune.
    public bool StopLayerTune(Keys k) => _valueLayer != null && LayerBinding(k, CommandValues.TuneToggle)
        && _context.GetMainWindow()?.TurnTuneCarrierOff() == true;

    private static bool BindsCommand(KeyCommands table, Keys k, CommandValues id) =>
        table.KeyDictionary != null &&
        table.KeyDictionary.TryGetValue(k, out var entries) &&
        entries.Exists(e => e.KeyDef.Id == id);
    private void DisplayMemoryHandler() => _context.DisplayMemory();
    private void CycleContinuousHandler() => _context.CycleContinuous();
    private void StartPanningHandler() => _context.StartPanning();

    #endregion

    #region Scan Handlers

    private void BeginScanHandler() => _context.BeginScan();
    private void UseSavedScanHandler() => _context.UseSavedScan("");
    private void StopScanHandler() => _context.StopScan();
    private void MemoryScanHandler() => _context.MemoryScan();

    #endregion

    #region Logging Handlers

    private void BringUpLogFormHandler()
    {
        // Get the ADIF tag for the current command.
        var kt = Lookup(CommandId);
        var adifTag = kt?.ADIFTag ?? string.Empty;
        _context.BringUpLogForm(adifTag);
    }

    private void SetLogDateTimeHandler() => _context.SetLogDateTime();
    private void FinalizeLogHandler() => _context.FinalizeLog();
    private void GetLogFileNameHandler() => _context.GetLogFileName();
    private void SearchLogHandler() => _context.SearchLog();
    private void LogStatsHandler() => _context.LogStats();
    private void LogPaneSwitchHandler() => _context.LogPaneSwitch();
    private void LogCharacteristicsHandler() => _context.ShowLogCharacteristics();
    private void LogOpenFullFormHandler() => _context.LogOpenFullForm();

    #endregion

    #region CW Handlers

    private void StopCWHandler()
    {
        var rig = _context.GetRigControl();
        if (rig != null)
        {
            rig.StopCW();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.stopped"), Radios.VerbosityLevel.Terse, false);
        }
        else
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical, true);
        }
    }

    #endregion

    #region Audio Volume Handlers

    private void AudioGainUpHandler()
    {
        var rig = _context.GetRigControl();
        if (rig != null) rig.AudioGain += 5;
    }

    private void AudioGainDownHandler()
    {
        var rig = _context.GetRigControl();
        if (rig != null) rig.AudioGain -= 5;
    }

    // Headphone/lineout gain handlers compute the clamped target locally and
    // speak it (matching the menu's AdjustValue pattern) — the FlexBase setters
    // enqueue the change asynchronously, so reading the property back right
    // after the set would announce the stale value.
    private void HeadphonesUpHandler() => AdjustOutputGain("On-radio headphone",
        r => r.HeadphoneGain, (r, v) => r.HeadphoneGain = v, +5);

    private void HeadphonesDownHandler() => AdjustOutputGain("On-radio headphone",
        r => r.HeadphoneGain, (r, v) => r.HeadphoneGain = v, -5);

    // QB Track A (2026-08-07): these used to refuse to run while PC audio was
    // on (!rig.PCAudio). The lineout jacks and the PC audio stream are
    // independent outputs — the radio drives both at once — so the gate was
    // wrong, and it was also silent (a bound key that did nothing). The
    // headphone handlers never gated; now the pair behaves identically.
    private void LineoutUpHandler() => AdjustOutputGain("On-radio line out",
        r => r.LineoutGain, (r, v) => r.LineoutGain = v, +5);

    private void LineoutDownHandler() => AdjustOutputGain("On-radio line out",
        r => r.LineoutGain, (r, v) => r.LineoutGain = v, -5);

    private void AdjustOutputGain(string label, Func<Radios.FlexBase, int> getter,
        Action<Radios.FlexBase, int> setter, int delta)
    {
        var rig = _context.GetRigControl();
        if (rig == null) return; // dispatcher already announced "no radio connected"
        int newVal = Math.Clamp(getter(rig) + delta, 0, 100);
        setter(rig, newVal);

        // LATEST, keyed by the gain's own label, so holding the key speaks
        // where it landed rather than every value on the way.
        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("audio.gain.output_level", ("label", label), ("newVal", newVal)),
            Radios.Speech.SpeechIntent.Latest,
            Radios.VerbosityLevel.Terse,
            coalesceKey: $"gain:{label}");
    }

    #endregion

    #region RIT / Zerobeat Handlers

    private void ClearRitHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        var r = rig.RIT;
        r.Value = 0;
        rig.RIT = r;
    }

    private void ZerobeatHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        if (rig.Mode != "CW")
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.zerobeat.requires_cw"), Radios.VerbosityLevel.Critical, true);
            return;
        }
        _ = ZeroBeatAndSay(rig);
    }

    /// <summary>
    /// Zero beat, then say what the radio answered and the frequency read back
    /// shows (#890): never "Zerobeat" for one that found nothing, and never
    /// that it did not move because nothing was heard.
    /// </summary>
    private async Task ZeroBeatAndSay(FlexBase rig)
    {
        try
        {
            var (outcome, hz) = await rig.ZeroBeat();
            if (outcome == ZeroBeatOutcome.NotAdmitted) TuningHandlers?.SayTuneRefused("zero beat");
            string? key = outcome switch
            {
                ZeroBeatOutcome.Moved => "settings.zerobeat.moved",
                ZeroBeatOutcome.NoChangeReported => "settings.zerobeat.no_change_reported",
                ZeroBeatOutcome.Refused => "settings.zerobeat.refused",
                ZeroBeatOutcome.NothingFound => "settings.zerobeat.nothing_found",
                _ => null,
            };
            if (key == null) return;
            string where = TuningHandlers?.FormatFreqForSpeech(hz) ?? "";
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get(key, ("frequency", where)),
                Radios.VerbosityLevel.Terse, true, subject: Radios.Speech.SpeechSubject.ZeroBeat);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("ZeroBeatAndSay: " + ex, System.Diagnostics.TraceLevel.Error);
        }
    }

    #endregion

    #region S-Meter / Meter Handlers

    /// <summary>
    /// Ctrl+J, Ctrl+S (and the Operations menu, and Settings): switch the
    /// S-meter between S-units and dBm, for this radio, for good.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A TOGGLE and not a second reading key (#337, replacing #306, ruled by
    /// Noel 2026-08-28 after talking to Don: <i>"I don't think that in talking
    /// to Don that we need to have both speakable, just add the toggle."</i>).
    /// One unit is live at a time and there is no second route to the other —
    /// two ways to ask one meter is duplication, and the deletion of the
    /// forced-dBm reading is as much the point of this change as the binding.
    /// </para>
    /// <para>
    /// The objection #306 was built on — that a mode is a state a blind
    /// operator can be in the wrong one of — is answered rather than ignored:
    /// the switch now says which way it went, it survives a restart, and
    /// Settings, Radios shows it without anyone pressing a key to find out.
    /// </para>
    /// <para>
    /// Ctrl+S because THE CHORD ECHOES THE KEY IT RELATES TO — Ctrl+S reads
    /// the S-meter, Ctrl+J then Ctrl+S changes what Ctrl+S reads in. Ctrl+Shift+S
    /// was the first suggestion and is taken (SpeakStatus), as is most of the
    /// S family.
    /// </para>
    /// </remarks>
    private void SmeterDisplayHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            // This handler returned SILENTLY on a null rig until #337 gave it
            // a key. A key that does nothing is indistinguishable from a key
            // that is broken, and the same message Ctrl+S gives is the honest
            // one: the missing thing is the radio, not the command.
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"),
                Radios.VerbosityLevel.Critical);
            return;
        }
        rig.SmeterInDBM = !rig.SmeterInDBM;
        _context.GetMainWindow()?.SetupOperationsMenu();
        // Sprint 32 Track E, #128. dBm is the "on" end of the switch by the
        // same reading the menu label uses -- it is the non-default, the thing
        // you turned on. The point is that the two ends differ audibly, not
        // which one is philosophically higher.
        EarconPlayer.ToggleTone(rig.SmeterInDBM);
        // Speak the result — this handler was silent when invoked by key,
        // violating no-silent-keystrokes. A stale keymap binding parked on
        // Ctrl+Shift+W dispatched here instead of the Audio Workshop and the
        // only clue was the S-meter quietly "changing units" (2026-08-07
        // live finding). Speech makes any future mis-dispatch self-diagnosing.
        Radios.ScreenReaderOutput.Speak(
            rig.SmeterInDBM
                ? Radios.Lexicon.Get("audio.smeter.in_dbm")
                : Radios.Lexicon.Get("audio.smeter.in_s_units"),
            Radios.VerbosityLevel.Terse, true);
    }

    private void ReadSMeterHandler() => SpeakSMeter();

    /// <summary>
    /// The S-meter readout. THE ONLY ONE — every route to a meter reading
    /// comes through here, so no two of them can ever describe the meter
    /// differently.
    /// </summary>
    /// <remarks>
    /// It took a <c>forceDbm</c> parameter until #337, for the one-shot dBm
    /// chord of #306. With the chord turned into a toggle there is exactly one
    /// live unit and no second way to ask for the other, so the parameter was
    /// removed rather than left as a road nothing drives down.
    /// </remarks>
    private void SpeakSMeter()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical);
            return;
        }
        // Transmit is checked FIRST, and the unit does not change that: while
        // keyed, the S-meter is not describing anyone's signal, so either unit
        // answers with real forward power exactly as Ctrl+S always has.
        // The whole composition moved into SMeterReading.Spoken (#353) so the
        // Home S-meter field could stop rendering its own version. It read its
        // DISPLAY back verbatim, which in dBm produced "S meter -97" and above
        // S9 produced "S meter plus 4". Every branch below is preserved
        // exactly; the words simply live in one place now.
        //
        // Transmit is checked FIRST in there, and the unit does not change it:
        // while keyed the meter is not describing anyone's signal, so either
        // unit answers with real forward power — this read "Power 0" for 174 mW
        // of measured RF before it named a unit.
        //
        // dBm reads RawSMeter, not SMeter: the meter as the radio sent it.
        // SMeter returns dBm too when the mode is on, so the two agree — but
        // RawSMeter says what it means without depending on a mode being read
        // twice, and it answered a permanent zero until #295 fixed the field
        // that shadowed it.
        //
        // The over-S9 excess comes from the one place that knows the rule. It
        // was computed inline here and inline again in the status builder, and
        // the two drifted — this one multiplied by ten, that one by six, so
        // 4 dB over S9 was announced as "S9 plus 40" on one surface and
        // "S9 plus 24" on the other.
        string msg = Radios.SMeterReading.Spoken(
            rig.Transmit,
            Radios.FlexBase.FormatForwardPowerSpoken(rig.ForwardPowerWatts),
            rig.SmeterInDBM,
            rig.RawSMeter,
            (int)rig.SMeter);

        // LATEST: an S-meter reading superseded by a newer one has no value -
        // the operator wants the signal now, not a recital of the last five.
        //
        // QUERY, because this key asks a question - it does not sweep a value
        // (#264, from Don's "I hit ctrl+s and it just lags", 2026-08-26, and
        // measured again at the radio 2026-08-27). Classed as a value, a quick
        // second press was read as sweeping: each press pushed the settle timer
        // out, so hammering the key was SILENT until released, and a repeat of
        // the same reading was then dropped as a duplicate, so on a steady
        // signal the second press said nothing at all.
        //
        // Query says the three things this key needs in one word. A re-press is
        // never a sweep, so it answers straight away instead of waiting out a
        // settle. A newer press never defers the pending answer. And "still S9"
        // is spoken rather than swallowed - on a meter, the repetition IS the
        // information.
        //
        // This carried a repeatWhileHeld flag until 2026-08-27. It was the only
        // caller of it, and Query replaces it outright rather than sitting
        // beside it.
        //
        // ONE COALESCE KEY, and the collapse is a decision (#337). It used to
        // split on the unit - "smeter-dbm" or "smeter" - because #306 let both
        // readings be taken of one signal, and a shared key would have let the
        // second answer silence the first. With one unit live at a time there
        // is nothing to protect the other from, and the honest shape is the
        // one key: this reading, whatever unit it is in.
        //
        // THE SEAM THAT NEEDED CHECKING: press the toggle, then Ctrl+S at
        // once. Two readings in different units now share a key, so a
        // duplicate-drop would swallow the second - which is #264's silence
        // wearing a new coat. It does not, and Query is why: a query is exempt
        // from the duplicate-drop and never has its timer pushed out, so a
        // deliberate press always answers. SMeterUnitToggleTests pins that,
        // including the case where BOTH readings render identically.
        Radios.ScreenReaderOutput.Speak(
            msg,
            Radios.Speech.SpeechIntent.Latest,
            Radios.VerbosityLevel.Terse,
            coalesceKey: "smeter",
            kind: Radios.Speech.SpeechCoalesceKind.Query);
    }

    /// <summary>
    /// Ctrl+Alt+M. The same switch as Ctrl+J then Ctrl+T, so it goes through the
    /// same method.
    /// </summary>
    /// <remarks>
    /// This used to flip <c>MeterToneEngine.Enabled</c> itself and repeat the
    /// announcement inline, which is precisely the drift
    /// <c>MeterToneEngine.ToggleEnabled</c> was written to prevent — and it had
    /// already drifted: this copy spoke without interrupting and earconned
    /// before speaking, while the leader-layer copy interrupted and spoke
    /// first. Two keys for one switch is fine. Two keys that describe the
    /// switch differently is a bug report waiting to be filed.
    /// </remarks>
    private void ToggleMeterTonesHandler() => MeterToneEngine.ToggleEnabled();

    private void CycleMeterPresetHandler()
    {
        MeterToneEngine.CyclePreset();
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.meter.preset",
            ("preset", MeterToneEngine.CurrentPreset)), Radios.VerbosityLevel.Terse);
    }

    private void SpeakMetersHandler() => MeterToneEngine.SpeakMeters();

    #endregion

    #region TX Filter Handlers

    // These four flat chords are a DOOR onto the transmit edges, and since
    // #527 they walk by the same width-adaptive ladder the filter layer and
    // the bracket chords do — so an edge moves the same distance whichever
    // door the operator came in by. They stepped by a hard-coded 50, which
    // the register's count of "three step rules" had missed; it was a
    // fourth. The 50s that remain below are the RAIL — the radio's minimum
    // transmit width — and that is a different number that happens to match.

    private void TXFilterLowDownHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        int newLow = Math.Max(0, rig.TXFilterLow - FreqOutHandlers.TxFilterStep(rig));
        EarconPlayer.FilterEdgeMoveTone(true);
        rig.SetTXFilter(newLow, null, SayTxLowMoved);
    }

    private void TXFilterLowUpHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        int newLow = rig.TXFilterLow + FreqOutHandlers.TxFilterStep(rig);
        if (newLow >= rig.TXFilterHigh - 50)
        {
            newLow = rig.TXFilterHigh - 50;
            EarconPlayer.FilterBoundaryHitTone(true);
        }
        else
        {
            EarconPlayer.FilterEdgeMoveTone(true);
        }
        rig.SetTXFilter(newLow, null, SayTxLowMoved);
    }

    private void TXFilterHighDownHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        int newHigh = rig.TXFilterHigh - FreqOutHandlers.TxFilterStep(rig);
        if (newHigh <= rig.TXFilterLow + 50)
        {
            newHigh = rig.TXFilterLow + 50;
            EarconPlayer.FilterBoundaryHitTone(false);
        }
        else
        {
            EarconPlayer.FilterEdgeMoveTone(false);
        }
        rig.SetTXFilter(null, newHigh, SayTxHighMoved);
    }

    private void TXFilterHighUpHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        int newHigh = Math.Min(10000, rig.TXFilterHigh + FreqOutHandlers.TxFilterStep(rig));
        EarconPlayer.FilterEdgeMoveTone(false);
        rig.SetTXFilter(null, newHigh, SayTxHighMoved);
    }

    // #747 round seven: the four chords say what FlexLib set, after the
    // write, in their own words when it took the step as asked.
    private static void SayTxLowMoved(Radios.FilterApplied applied)
        => Radios.ScreenReaderOutput.Speak(Radios.FilterReadouts.Tx(applied,
            (l, h) => Radios.Lexicon.Get("audio.tx_filter.low_moved", ("newLow", l), ("width", Radios.HertzSpeech.WholeHertz(h - l))),
            Radios.ScreenReaderOutput.CurrentVerbosity), Radios.VerbosityLevel.Terse);

    private static void SayTxHighMoved(Radios.FilterApplied applied)
        => Radios.ScreenReaderOutput.Speak(Radios.FilterReadouts.Tx(applied,
            (l, h) => Radios.Lexicon.Get("audio.tx_filter.high_moved", ("newHigh", h), ("width", Radios.HertzSpeech.WholeHertz(h - l))),
            Radios.ScreenReaderOutput.CurrentVerbosity), Radios.VerbosityLevel.Terse);

    private void SpeakTXFilterHandler() => SpeakTXFilterWidth();

    #endregion

    #region Dialog / Feature Handlers

    private void ShowMenusHandler() => _context.ShowMenus();

    // ── Former hard-wired meta-command handlers (QB Track H) ──

    private void ToggleLoggingModeHandler()
    {
        var mw = _context.GetMainWindow();
        if (mw == null) return;
        mw.ToggleLoggingMode();
    }

    private void ToggleFreqReadoutHandler() => _context.GetMainWindow()?.ToggleFreqReadoutCommand();

    private void SpeakRXFilterHandler() => SpeakRXFilterWidth();
    private void ReverseBeaconHandler() => _context.ShowReverseBeacon();
    private void DXClusterHandler() => _context.ShowDXCluster();
    private void StationLookupHandler() => _context.StationLookup();
    private void GatherDebugHandler() => _context.GatherDebug();
    private void ATUMemoriesHandler() => _context.ShowATUMemories();
    private void RebootHandler() => _context.RebootRadio();
    private void TXControlsHandler() => _context.ShowTXControls();
    /// <summary>
    /// Turn PC audio on or off, and SAY what happened.
    /// </summary>
    /// <remarks>
    /// The context delegate changes the state and records the operator's
    /// choice; it does not speak, and until Sprint 32 Track G neither did
    /// this. The command had no key, so the only way to reach it was the
    /// Command Finder — where an operator chose "PC audio on/off", heard
    /// nothing at all, and had no way to learn whether the audio they could
    /// not hear was off on purpose. Task #130 puts a chord on this command
    /// (Ctrl+J, Ctrl+A then; Ctrl+J, Ctrl+P since Sprint 44), which would have
    /// shipped the same silence.
    ///
    /// <para>The wording is lifted from the Radio menu's own PC Audio item so
    /// the two surfaces speak with one vocabulary, INCLUDING its third case:
    /// the state is read back off the radio rather than assumed from the
    /// request, because turning PC audio on can fail — no usable sound
    /// device — and announcing the wish rather than the outcome is how you get
    /// "PC audio on" while nothing plays.</para>
    /// </remarks>
    private void PCAudioHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.SpeakNoRadioConnected(
                Radios.Lexicon.Get("settings.pc_audio.action_label"));
            return;
        }

        bool wanted = !rig.PCAudio;
        // PCAudioToggle (globals.vb) is the state change and plays the tone
        // itself, from the radio's read-back. No tone here: until the #128
        // sweep audit (2026-08-21) this handler ALSO toned, so the chord road
        // sounded twice per press while the menu and Settings roads sounded
        // once — the exact inconsistency the sweep exists to remove. The tone
        // lives at the state change, not at the control.
        _context.PCAudioToggle();

        bool actual = rig.PCAudio;
        // Keyed pc-audio (#503): this outcome covers any earlier PC-audio
        // line still unheard, and is itself covered only by the next one.
        Radios.ScreenReaderOutput.Speak(
            actual ? Radios.Lexicon.Get("audio.pc_audio.on")
            : wanted ? Radios.Lexicon.Get("audio.pc_audio.could_not_start")
            : Radios.Lexicon.Get("audio.pc_audio.off"),
            Radios.Speech.SpeechIntent.Queue,
            Radios.VerbosityLevel.Terse,
            subject: Radios.Speech.SpeechSubject.PcAudio);
    }
    private void AudioSetupHandler() => _context.AudioSetup();
    private void ContextHelpHandler() => _context.GetMainWindow()?.ShowCommandFinder();

    private void OpenAudioWorkshopHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.AudioWorkshopDialog.ShowOrFocus(rig, 0));
    }

    /// <summary>
    /// The Operator alarms dialog (#566), the same call the Tools menu makes.
    /// No rig is fetched: the dialog reads the running subsystem through
    /// OperatorAlarmHost and explains itself when no radio is attached.
    /// </summary>
    private void OpenOperatorAlarmsHandler()
    {
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.OperatorAlarmsDialog.Show(System.Windows.Window.GetWindow(mw)));
    }

    private void StartAudioCheckHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.CheckYourAudioDialog.ShowOrFocusAndStartCheck(rig));
    }

    /// <summary>
    /// Ctrl+J, Alt+C (#835): open Check your audio. Opens only; a check starts
    /// from inside the window, with Start or Ctrl+Enter.
    /// </summary>
    private void OpenCheckYourAudioHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.CheckYourAudioDialog.ShowOrFocus(rig));
    }

    /// <summary>
    /// Open the tracking notch filters (#482).
    ///
    /// <para>No <c>LeaderNoRadio()</c> gate here, deliberately, though this is
    /// a radio command. <see cref="Dialogs.TNFLauncher"/> already refuses a
    /// null rig with a sentence that says what is missing, and refusing in two
    /// places means two chances for the two sentences to drift apart. The
    /// launcher's is the better one anyway: it also covers the case that has a
    /// radio but no receive slice yet, which this gate cannot see.</para>
    /// </summary>
    private void OpenTrackingNotchesHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.TNFLauncher.Show(rig));
    }

    #endregion

    #region Tuning Handlers

    /// <summary>
    /// Is this chord the operator's tune key? Read from the live key table, so
    /// a remap is honoured. Tune is a Radio-scope command and never reaches a
    /// dialog through the registry; Check your audio asks here and takes it
    /// itself (2026-11-02), because its refusal tells the operator to turn
    /// tune off.
    /// </summary>
    internal static bool IsTuneKey(Keys k) =>
        _globalRoutingOwner?.Lookup(k)?.KeyDef?.Id == CommandValues.TuneToggle;

    private void TuneToggleHandler()
    {
        if (_context.GetRigControl() == null) return;
        _context.GetMainWindow()?.ToggleTuneCarrier();
    }

    private void ATUTuneHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null) return;
        // #1127 (J4): with no ATU the press still sends a plain tune carrier in
        // manual type (the type such a radio has); only a type that would ask
        // an absent ATU to tune is refused here.
        if (Radios.TunePress.For(rig.HasATU, rig.FlexTunerType) == Radios.TunePressOutcome.NoTuner)
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.atu.none_on_radio"), Radios.VerbosityLevel.Critical);
            return;
        }
        _context.GetMainWindow()?.StartATUTuneCycle();
    }

    private void ToggleMetersHandler() => _context.GetMainWindow()?.ToggleMetersPanel();

    #endregion

    #region Status Handlers

    /// <summary>
    /// The Speak Status key's sentence as far as the radio and push to talk
    /// (#1419, repair round 5; Codex's re-check of round 4): the slice status,
    /// then push to talk's own status when a key of ours is down. Until the
    /// radio has reported transmitting for that key, the lead says the
    /// receive form rather than "Transmitting on" from the Mox cache, so it
    /// cannot contradict "transmit requested, ... the radio has not reported
    /// transmitting" after it. A key with no radio watch, and every press once
    /// the radio has reported it, read as before. Static, so a windowless test
    /// can assemble the whole sentence with the real builder and controller.
    /// </summary>
    internal static string SpeakStatusRadioAndKey(FlexBase? rig, PttSafetyController? ptt)
    {
        bool keyReported = ptt?.KeyingUnconfirmed != true;
        var msg = RadioStatusBuilder.BuildFullSliceStatus(rig!, transmitReported: keyReported);

        // Append PTT detail if transmitting
        var pttStatus = ptt?.GetSpokenStatus();
        if (pttStatus != null) msg = msg + ", " + pttStatus;
        return msg;
    }

    private void SpeakStatusHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        var msg = SpeakStatusRadioAndKey(rig, mw?.PttControllerForStatus);

        // Append filter edge mode if active
        var filterEdge = mw?.GetFilterEdgeStatus();
        if (filterEdge != null) msg = msg + ", " + filterEdge;

        // Append tuning mode
        var tuningMode = mw?.GetTuningModeStatus();
        if (tuningMode != null) msg = msg + ", " + tuningMode;

        // Append frequency readout state if off
        var freqReadout = mw?.GetFreqReadoutStatus();
        if (freqReadout != null) msg = msg + ", " + freqReadout;

        // Append filter preset if on a named preset
        var filterPreset = mw?.GetFilterPresetStatus();
        if (filterPreset != null) msg = msg + ", " + filterPreset;

        // Append meter tone state if active
        var meterStatus = mw?.GetMeterStatus();
        if (meterStatus != null) msg = msg + ", " + meterStatus;

        Radios.ScreenReaderOutput.Speak(msg, Radios.VerbosityLevel.Terse, true);
    }

    // ── The recorder (#787) ─────────────────────────────────────────
    // Each is a door through RecorderControls, which words and speaks the
    // outcome; a refusal (no radio, transmitting, nothing recorded) is a
    // sentence from there, so these need no radio gate of their own.
    private void RecordActiveSliceHandler() =>
        _ = RecorderControls.ToggleSliceRecordAsync(_context.GetRigControl(), Radios.SliceRecorderTarget.ActiveSlice);
    private void PlayActiveSliceHandler() =>
        _ = RecorderControls.ToggleSlicePlayAsync(_context.GetRigControl(), Radios.SliceRecorderTarget.ActiveSlice);
    private void RecordToFileHandler() =>
        _ = RecorderControls.ToggleComputerRecordAsync(_context.GetRigControl());
    private void PlayFromComputerHandler() =>
        _ = RecorderControls.ToggleComputerPlayAsync(_context.GetRigControl());

    /// <summary>The VOX send box (#835): the one door the other doors share.</summary>
    private void ToggleVoxSendBoxHandler() => VoxSendBoxControl.Toggle();

    /// <summary>
    /// The recordings dialog (#787, Tape Deck track 4). Opens with no radio:
    /// the recordings are on this computer.
    /// </summary>
    private void OpenRecordedQsosHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.RecordedQsosDialog.Show(rig));
    }

    /// <summary>
    /// Play takes (Unified takes, #864). Opens with no radio and over
    /// SmartLink: the takes are on this computer. Never starts a check or keys.
    /// </summary>
    private void OpenPlayTakesHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        mw?.Dispatcher.Invoke(() => Dialogs.PlayTakesDialog.Show(rig));
    }

    private void MuteSliceHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical, true);
            return;
        }
        bool newMute = !rig.SliceMute;
        rig.SliceMute = newMute;
        string letter = rig.VFOToLetter(rig.RXVFO);
        ToggleFeedback.Announce("Slice " + letter + " mute", newMute,
            sentence: newMute
                ? Radios.Lexicon.Get("audio.mute.slice_muted", ("letter", letter))
                : Radios.Lexicon.Get("audio.mute.slice_unmuted", ("letter", letter)),
            speak: said => Radios.ScreenReaderOutput.Speak(said, Radios.VerbosityLevel.Terse, true));
    }

    private void MuteAllSlicesHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical, true);
            return;
        }
        bool target = !rig.AllMySlicesMuted;
        rig.SetAllMySlicesMute(target);
        ToggleFeedback.Announce("All slices mute", target,
            sentence: target
                ? Radios.Lexicon.Get("audio.mute.all_slices_muted")
                : Radios.Lexicon.Get("audio.mute.all_slices_unmuted"),
            speak: said => Radios.ScreenReaderOutput.Speak(said, Radios.VerbosityLevel.Terse, true),
            tone: EarconPlayer.ToggleAllTone);
    }

    private void ReleaseAllExtraSlicesHandler()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical, true);
            return;
        }
        int before = rig.MyNumSlices;
        if (before <= 1)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.slice.only_one_active"), Radios.VerbosityLevel.Terse, true);
            return;
        }
        if (rig.ReleasingExtrasWouldHitTransmit)
        {
            FlexBase.SayReleaseRefusedWhileTransmitting();
            return;
        }
        bool wasSplit = rig.IsSplit;
        if (rig.ReleaseAllExtraSlices())
        {
            EarconPlayer.MuteAllOnTone();
            int removed = before - 1;
            string keptLetter = rig.VFOToLetter(rig.RXVFO);
            Radios.ScreenReaderOutput.Speak(
                SliceSentence.Released(rig, removed == 1
                    ? Radios.Lexicon.Get("settings.slice.released_extras_one",
                        ("removed", removed), ("keptLetter", keptLetter))
                    : Radios.Lexicon.Get("settings.slice.released_extras_many",
                        ("removed", removed), ("keptLetter", keptLetter)), wasSplit),
                Radios.VerbosityLevel.Terse, true);
        }
    }

    private void ShowStatusDialogHandler()
    {
        var rig = _context.GetRigControl();
        var mw = _context.GetMainWindow();
        // #320: tuning mode and active preset, from the same two accessors
        // SpeakStatusHandler reads. Handed over as suppliers because the
        // dialog rebuilds itself every five seconds and both values move
        // while it is open.
        var dialog = new Dialogs.StatusDialog
        {
            Rig = rig,
            TuningModeStatus = mw == null ? null : mw.GetTuningModeStatus,
            FilterPresetStatus = mw == null ? null : mw.GetFilterPresetDisplayedStatus,
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// Open the list of things the radio said that were not delivered.
    /// </summary>
    /// <remarks>
    /// <b>Asks the context for nothing.</b> Every other dialog handler here
    /// starts by fetching the rig; this one must not, because it has to work
    /// with no radio, with a disconnected one, with the picker open and after
    /// the screen reader binding has been replaced. The store it reads is
    /// application-lifetime and was started before speech was.
    /// </remarks>
    private void ShowUndeliveredDetailsHandler()
    {
        var dialog = new Dialogs.UndeliveredDetailsDialog();
        dialog.ShowDialog();
    }

    private void SpeakTxStatusHandler()
    {
        var mw = _context.GetMainWindow();
        var rig = _context.GetRigControl();

        // Context-aware ordering (Noel, field use 2026-08-11: "I really don't
        // need to hear my TX before mic if we're going to use this to monitor
        // audio"). Transmit state is only information when the operator does
        // not already know it — and they just keyed the radio. So while
        // transmitting, LEAD with the live mic-audio verdict (the one thing
        // they lack) and let the status follow; while receiving, the status
        // is the entire point and stays exactly as before.
        //
        // The recent (~1.5 s) peak follows the level back down, unlike the
        // whole-transmit peak, so riding mic gain hears the effect live.
        if (rig != null && rig.Transmit)
        {
            string verdict = rig.ScMicRecentDb > -140f
                ? FormatMicVerdict(rig.ScMicRecentDb)
                : Radios.Lexicon.Get("audio.mic.no_reading_yet");
            var status = mw?.GetPttStatusText();
            string text = status != null ? verdict + ". " + status : verdict;
            Radios.ScreenReaderOutput.Speak(text, Radios.VerbosityLevel.Terse, true);
            return;
        }

        Radios.ScreenReaderOutput.Speak(
            mw?.GetPttStatusText() ?? Radios.Lexicon.Get("settings.ptt.receiving"),
            Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Format a mic-audio reading for speech. The wording, the figures, and
    /// the room observation all come from <see cref="MicAudioReport"/> so this
    /// key and the two reading fields can never drift apart.
    /// </summary>
    private string FormatMicVerdict(float peakDb, bool lastTransmit = false)
    {
        return MicAudioReport.Compose(
            _context.GetRigControl(),
            lastTransmit
                ? Radios.Lexicon.Get("audio.mic.label_last_transmit")
                : Radios.Lexicon.Get("audio.mic.label_live"),
            peakDb,
            live: !lastTransmit);
    }

    // #70: this used to read a single stored string, which was one press too
    // shallow to be useful — anything spoken between hearing something and
    // asking for it again had already overwritten it. The walk now goes back
    // through the last ten utterances, and pressing again promptly steps
    // further back. The whole mechanism lives in ScreenReaderOutput, where the
    // history is recorded; this stays a one-liner so the key and the memory
    // cannot drift apart.
    private void RepeatLastMessageHandler()
    {
        if (!Radios.ScreenReaderOutput.RepeatRecent())
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.repeat.no_previous_message"));
    }

    // #153. Mirrors the speech walk one modifier away, and the empty case
    // SPEAKS rather than sending anything in CW: an operator who presses this
    // and hears nothing cannot tell "no history" from "the key is dead", and
    // answering a question about CW in CW would be a poor joke when the answer
    // is that there is no CW to give.
    private void RepeatLastCwHandler()
    {
        if (!Radios.ScreenReaderOutput.RepeatRecentCw())
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.repeat.no_recent_cw"), Radios.VerbosityLevel.Critical);
    }

    // #433. The forward twin of RepeatLastMessageHandler, and it shares its
    // empty-case sentence: "nothing recorded yet" is the same fact whichever
    // way you were walking.
    private void RepeatNextMessageHandler()
    {
        if (!Radios.ScreenReaderOutput.RepeatRecentNewer())
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.repeat.no_previous_message"));
    }

    // #433. Copies the message the walk is sitting on. CurrentRecent() does not
    // move the cursor and refreshes the walk's clock, so you can walk back,
    // think, and copy the one you actually heard rather than whatever the
    // six-second timeout reset you to.
    //
    // Spoken confirmation is CRITICAL and deliberate: a clipboard is invisible.
    // A copy that says nothing is indistinguishable from a key that did
    // nothing, and the operator would only find out at the paste.
    private void CopyRecentMessageHandler()
    {
        string text = Radios.ScreenReaderOutput.CurrentRecent();
        if (string.IsNullOrEmpty(text))
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.repeat.no_previous_message"));
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text);
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.repeat.copied"), Radios.VerbosityLevel.Critical);
        }
        catch (Exception ex)
        {
            // The clipboard is genuinely refusable - another process can hold
            // it open - so this is a real outcome, not a defensive shrug, and
            // it must be SAID rather than swallowed.
            JJTrace.Tracing.TraceLine("CopyRecentMessage: clipboard refused: " + ex.Message,
                System.Diagnostics.TraceLevel.Warning);
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.repeat.copy_failed"), Radios.VerbosityLevel.Critical);
        }
    }

    // #269. Reads DiagnosticSnapshot.BuildStamp — the same assembler the About
    // page uses — rather than reaching for the assembly itself, because a
    // second version-reporting path is how About and the spoken answer end up
    // disagreeing about what is running.
    //
    // NO COMMIT HASH, deliberately, and this departs from the task's own
    // suggested wording. feedback_numeric_identifiers is explicit: say
    // "version 4.1.16.3", not "commit 9410f7dc" — Eloquence drops into NATO
    // phonetics for hex and the operator has to ask for repeats. The SHA is
    // still in Help, About and in every diagnostic capture, which is where hex
    // is the authoritative identifier and belongs. This chord exists to be read
    // back down a phone.
    //
    // Critical verbosity: someone who asks which build they are on wants the
    // answer even with speech turned down.
    private void SpeakVersionHandler()
    {
        var build = Radios.DiagnosticSnapshot.BuildStamp;

        string text;
        if (string.IsNullOrEmpty(build.Version))
        {
            text = Radios.Lexicon.Get("settings.build.unavailable");
        }
        else
        {
            string configuration = string.IsNullOrEmpty(build.Configuration)
                ? "unknown build type" : build.Configuration;
            text = string.IsNullOrEmpty(build.DateSpoken)
                ? Radios.Lexicon.Get("settings.build.spoken_no_date",
                    ("version", build.Version), ("configuration", configuration))
                : Radios.Lexicon.Get("settings.build.spoken",
                    ("version", build.Version), ("configuration", configuration),
                    ("date", build.DateSpoken));
        }

        _context.Trace("Leader:speak version — " + text);
        Radios.ScreenReaderOutput.Speak(text, Radios.VerbosityLevel.Critical);
    }

    /// <summary>
    /// JJ key Alt+W (#154): the window census, as a list. The snapshot is
    /// taken inside the dialog's constructor, before the dialog is shown, so
    /// the list describes the screen as it was when the key was pressed.
    /// Same dispatcher hand-off as the key help: the chord can arrive on a
    /// thread that is not the main window's.
    /// </summary>
    private void ShowWhatIsOnMyScreen()
    {
        _context.Trace("Leader:what is on my screen");
        var mw = _context.GetMainWindow();
        if (mw != null)
            mw.Dispatcher.Invoke(() => Dialogs.WhatIsOnMyScreenDialog.Present());
        else
            Dialogs.WhatIsOnMyScreenDialog.Present();
    }

    private void CycleVerbosityHandler()
    {
        var newLevel = Radios.ScreenReaderOutput.CycleVerbosity();
        // Persist immediately
        SaveVerbositySetting();
    }

    // Ctrl+J then Ctrl+T. The wording and the earcons live on the engine so this and
    // the Meter Tones menu item say the same thing (Sprint 32 Track B).
    private void ToggleMeterTonesGlobalHandler() => MeterToneEngine.ToggleEnabled();

    private void ToggleEarconMute()
    {
        EarconPlayer.EarconsEnabled = !EarconPlayer.EarconsEnabled;
        // Sprint 32 Track E, #128, and this one is asymmetric on purpose.
        // Turning alert sounds ON gets a tone -- the tone IS the proof the
        // thing you just switched on is working, which no other toggle can
        // offer. Turning them off gets silence, because playing an alert sound
        // to confirm that alert sounds are off would be the joke it sounds
        // like. The speech below covers the off direction.
        ToggleFeedback.Announce("Alert sounds", EarconPlayer.EarconsEnabled,
            sentence: EarconPlayer.EarconsEnabled
                ? Radios.Lexicon.Get("earcon.alerts_on")
                : Radios.Lexicon.Get("earcon.alerts_off"),
            speak: said => Radios.ScreenReaderOutput.Speak(said, Radios.VerbosityLevel.Terse, true),
            tone: on => { if (on) EarconPlayer.ToggleTone(true); });
        // Save to config
        var configDir = _context.GetConfigDirectory?.Invoke();
        if (configDir != null)
        {
            bool on = EarconPlayer.EarconsEnabled;
            if (!AudioOutputConfig.UpdateSaved(configDir, c => c.EarconsEnabled = on, _context.GetMainWindow?.Invoke()?.CurrentAudioConfig))
                AudioOutputConfig.SayChoiceNotSaved();
        }
    }

    /// <summary>
    /// How long the verbosity save waits for the operator to stop cycling.
    /// </summary>
    ///
    /// Long enough to ride out a run of presses - the cycle is three-way, so
    /// getting from Chatty to Off is two taps and changing your mind is a
    /// third - and short enough that closing the application straight after a
    /// press still lands the write.
    private const int VerbositySaveDebounceMs = 1500;

    private static System.Threading.Timer? _verbositySaveTimer;
    private static readonly object _verbositySaveLock = new object();

    /// <summary>
    /// A verbosity the operator chose before the saved config reached the
    /// engine (#1014, repair round 1). The first power-on's
    /// <see cref="AudioOutputConfig.Apply"/> sets the saved level, and the
    /// debounced save used to read the live level after that, so a level
    /// already announced was undone and the old one written back. The choice
    /// is held here until <see cref="KeepVerbosityChosenBeforeLoad"/> puts it
    /// back after that Apply, and the save writes the choice, not whatever the
    /// engine holds when the timer fires.
    /// </summary>
    private static Radios.VerbosityLevel? _verbosityChosenBeforeLoad;

    /// <summary>
    /// Counts verbosity choices, from the key and from Settings (#1014, repair
    /// round 2). A pending save carries the count it was armed with and writes
    /// nothing when a later choice has been made since, so an older level is
    /// never saved over a newer one.
    /// </summary>
    private static long _verbosityChoiceGen;

    /// <summary>
    /// Held across a verbosity save's sample and write, and by a Settings
    /// choice before it is saved (#1014, repair round 2): a save already
    /// writing finishes before Settings writes its level, never after.
    /// Taken before <see cref="_verbositySaveLock"/>, never inside it.
    /// </summary>
    private static readonly object _verbosityWriteLock = new object();

    /// <summary>
    /// Called right after the first power-on applies the saved audio config
    /// (MainWindow.PowerNowOn): a verbosity chosen before then is put back
    /// in the engine, so the level the operator heard announced is the level
    /// in force, and the pending save (if it has not run) writes it. Does
    /// nothing when no choice is pending. UI thread.
    /// </summary>
    /// <returns>The level put back, or null when none was held; the caller
    /// writes it into the config object it holds (repair round 2), so a later
    /// whole-object save of that object carries it.</returns>
    public static Radios.VerbosityLevel? KeepVerbosityChosenBeforeLoad()
    {
        Radios.VerbosityLevel? chosen;
        lock (_verbositySaveLock)
        {
            chosen = _verbosityChosenBeforeLoad;
            if (chosen is { } level) Radios.ScreenReaderOutput.CurrentVerbosity = level;
            _verbosityChosenBeforeLoad = null;
        }
        if (chosen is { } kept)
            JJTrace.Tracing.TraceLine(
                $"Verbosity chosen before the saved config loaded is kept over the saved level: {kept}",
                System.Diagnostics.TraceLevel.Info);
        return chosen;
    }

    /// <summary>
    /// A verbosity chosen in Settings (#1014, repair round 2, Codex's
    /// blocker): the latest choice wins, whichever path made it. A level the
    /// key held for the first power-on yields, and a save the key armed and
    /// has not yet run writes nothing; one already writing finishes first, so
    /// Settings' own save, which follows this, lands last. Called by the
    /// Settings commit before its config is applied and saved. UI thread.
    /// </summary>
    public static void VerbosityChosenElsewhere(string where)
    {
        Radios.VerbosityLevel? yielded;
        lock (_verbosityWriteLock)
        lock (_verbositySaveLock)
        {
            _verbosityChoiceGen++;
            yielded = _verbosityChosenBeforeLoad;
            _verbosityChosenBeforeLoad = null;
            _verbositySaveTimer?.Dispose();
            _verbositySaveTimer = null;
        }
        if (yielded is { } held)
            JJTrace.Tracing.TraceLine(
                $"Verbosity: a choice made in {where} is the latest; the level the key held for the first power-on ({held}) yields to it",
                System.Diagnostics.TraceLevel.Info);
    }

    /// <summary>
    /// Persist current verbosity to audio config, once the operator has
    /// settled on a level.
    ///
    /// Debounced and off the UI thread. Cycling is a three-way toggle, so a
    /// deliberate change is often several presses in a second; saving on each
    /// one meant a read-modify-write of the whole audio config per keystroke,
    /// synchronously, while the operator was still pressing the key.
    ///
    /// The write itself is a full CaptureFromEngine so the rest of the audio
    /// config is not clobbered by a partial save.
    /// </summary>
    private void SaveVerbositySetting()
    {
        var configDir = _context.GetConfigDirectory?.Invoke();
        if (configDir == null)
        {
            // Silent failure here is how a setting appears not to persist, so
            // say so in the trace rather than just returning.
            JJTrace.Tracing.TraceLine(
                "SaveVerbositySetting: no config directory - verbosity NOT saved.",
                System.Diagnostics.TraceLevel.Warning);
            return;
        }

        lock (_verbositySaveLock)
        {
            // The choice is held for the next power-on's Apply to keep (#1014,
            // repair round 1). Held whether or not the engine already holds a
            // saved config (repair round 3, Codex's note): Settings' Apply sets
            // that flag with no radio, and a power-on that applies the saved
            // level before this save runs would otherwise undo the choice and
            // the save would then write the old level. Only a Settings choice
            // (VerbosityChosenElsewhere) or the put-back ends the hold.
            _verbosityChosenBeforeLoad = Radios.ScreenReaderOutput.CurrentVerbosity;
            long gen = ++_verbosityChoiceGen;
            _verbositySaveTimer?.Dispose();
            _verbositySaveTimer = new System.Threading.Timer(
                _ => FlushVerbositySaveIfStillTheChoice(configDir, gen),
                null,
                VerbositySaveDebounceMs,
                System.Threading.Timeout.Infinite);
        }
    }

    /// <summary>
    /// The key's armed save, run only when no later choice has been made
    /// since it was armed (#1014, repair round 2), under the write lock a
    /// Settings choice takes before its own save.
    /// </summary>
    private static void FlushVerbositySaveIfStillTheChoice(string configDir, long gen)
    {
        lock (_verbosityWriteLock)
        {
            long now;
            lock (_verbositySaveLock) now = _verbosityChoiceGen;
            if (now != gen)
            {
                JJTrace.Tracing.TraceLine(
                    "Verbosity save skipped: a later choice was made after this one was armed",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            FlushVerbositySave(configDir);
        }
    }

    private static void FlushVerbositySave(string configDir)
    {
        try
        {
            // Before the saved config reaches the engine, the verbosity is kept
            // alone, under the one lock every other choice made before then
            // takes (#1014): a load, capture and save of our own here could
            // interleave with the meter tones switch's or the VOX send box's
            // and write its older copy over theirs. KeepChoiceBeforeLoad loads
            // this same root (BaseConfigDir, which its own CanonicalDir folds
            // onto). It does nothing once the config is loaded, and returns
            // false then, so the save below carries the choice.
            // False with the config still not loaded is a save that was refused,
            // and said: there is nothing more to try, and saying it again helps nobody.
            // The choice, when one is held: between the first Apply and its
            // put-back the engine reads the SAVED level (repair round 1).
            Radios.VerbosityLevel chosen;
            lock (_verbositySaveLock) chosen = _verbosityChosenBeforeLoad ?? Radios.ScreenReaderOutput.CurrentVerbosity;
            int level = (int)chosen;
            if (AudioOutputConfig.KeepChoiceBeforeLoad(c => c.SpeechVerbosity = level, configDir))
            {
                JJTrace.Tracing.TraceLine(
                    $"Verbosity saved before the audio config loaded: {(Radios.VerbosityLevel)level}",
                    System.Diagnostics.TraceLevel.Verbose);
                return;
            }
            if (!AudioOutputConfig.EngineHoldsSavedConfig) return;
            // The verbosity alone, into the file and into the settings in use. The
            // engine is not captured: every other choice it holds has a save of its
            // own, and it holds the defaults when the file could not be read as the
            // radio connected.
            if (!AudioOutputConfig.UpdateSaved(configDir, c => c.SpeechVerbosity = level, Dialogs.AudioWorkshopDialog.AudioConfigSource?.Invoke()))
            {
                AudioOutputConfig.SayChoiceNotSaved();
                return;
            }
            JJTrace.Tracing.TraceLine(
                $"Verbosity saved: {chosen}",
                System.Diagnostics.TraceLevel.Verbose);
        }
        catch (Exception ex)
        {
            JJTrace.Tracing.TraceLine(
                $"SaveVerbositySetting failed: {ex.Message}",
                System.Diagnostics.TraceLevel.Warning);
        }
    }

    #endregion

    // ────────────────────────────────────────────────────────────────
    //  Why a command has no key — the unbound roster (task #130)
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Why a registry command ships with no default key.
    /// </summary>
    /// <remarks>
    /// Twenty-nine commands defaulted to <c>Keys.None</c> and only two carried
    /// any explanation, so nothing in the source told "menu-only on purpose"
    /// apart from "nobody ever assigned a key" — and the two want opposite
    /// treatment. Sprint 32 Track G annotated all of them. The distinction is
    /// the whole deliverable: it is what makes a future pass possible, and it
    /// is why this is an enum rather than a paragraph.
    /// </remarks>
    public enum UnboundReason
    {
        /// <summary>Reachable on a Ctrl+J leader chord. Bound, just not here —
        /// leader chords live in DoLeaderCommand, not in the registry, so the
        /// registry row honestly reads "no key".</summary>
        LeaderLayer,

        /// <summary>Reachable from a menu or another dialog, deliberately. A
        /// chord would be a second door to a room with one.</summary>
        MenuOrDialog,

        /// <summary>Command Finder and Hotkey Editor only, on purpose. Rare or
        /// slow enough that a reserved chord would cost more than it returns,
        /// and anyone who wants one can bind it.</summary>
        CommandFinderOnly,

        /// <summary>The slot is deliberately held EMPTY to protect a design
        /// decision. Do not fill it without reading why.</summary>
        Reserved,

        /// <summary>Had a chord on paper; something else consumed it first, so
        /// the chord never arrived. Now honestly unbound rather than
        /// pretending.</summary>
        Shadowed,

        /// <summary>The feature is gone. The command survives in the registry
        /// and answers with a "no longer supported" message. Binding a key to
        /// it would be binding a key to an apology.</summary>
        Retired,

        /// <summary>A default-key row with no command behind it at all — no
        /// KeyTable entry, so no handler, no description, and nothing in the
        /// Command Finder. Dead weight, kept only because removing rows from
        /// this table interacts with saved-default reconciliation.</summary>
        Vestigial,

        /// <summary>Nobody ever assigned one and nothing says why not. THE
        /// CANDIDATE STATE — if a command sits here, the next pass should
        /// either give it a key or move it to one of the reasons above.</summary>
        Unassigned,
    }

    /// <summary>One command's explanation for having no key.</summary>
    public sealed record UnboundNote(UnboundReason Reason, string Detail);

    /// <summary>The four tuning-by-step commands share one reason. DRAFT wording.</summary>
    /// <summary>
    /// The four tuning commands (#703 J4): with no radio, the slice row's own
    /// sentence (<c>connect.command_needs_radio</c>, Critical, as
    /// FreqOutHandlers.TuneByStepFromField says it); otherwise the one Home
    /// tuning path, <see cref="FreqOutHandlers.TuneByStep"/>.
    /// </summary>
    private void TuneFromCommand(bool coarse, int direction)
    {
        if (_context.GetRigControl() == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.command_needs_radio"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }
        _context.GetMainWindow()?.FreqHandlers?.TuneByStep(coarse, direction);
    }

    /// <summary>
    /// The four slice audio commands (#1377): one step of the active slice's
    /// volume or pan, through the Slice operations field's own code. With no
    /// radio, the slice row's sentence, as the tuning commands say it.
    /// </summary>
    /// <param name="volume">True for volume, false for pan.</param>
    /// <param name="direction">Above zero louder or to the right; below zero
    /// quieter or to the left.</param>
    private void SliceAudioFromCommand(bool volume, int direction)
    {
        if (_context.GetRigControl() == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.command_needs_radio"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }
        if (SliceAudioStepProbe != null)
        {
            SliceAudioStepProbe(volume, direction);
            return;
        }
        var handlers = _context.GetMainWindow()?.FreqHandlers;
        if (volume) handlers?.StepActiveSliceVolume(direction);
        else handlers?.StepActiveSlicePan(direction);
    }

    /// <summary>
    /// For tests only: when set, the four slice audio commands hand their
    /// step here (volume, direction) instead of to Home's
    /// <see cref="FreqOutHandlers"/>, so a test can count the calls and their
    /// signs without a main window. Null in the app.
    /// </summary>
    internal Action<bool, int>? SliceAudioStepProbe { get; set; }

    /// <summary>
    /// Every command that defaults to <c>Keys.None</c>, and why.
    /// </summary>
    /// <remarks>
    /// Kept beside <see cref="_defaultKeys"/> and CHECKED AGAINST IT at startup
    /// by ValidateKeyBindings, so a new unbound command cannot slip in without
    /// an explanation and an old one cannot linger here after being bound.
    /// A table nobody verifies rots into a description-drift defect within two
    /// sprints; this one fails loudly in the trace instead.
    /// </remarks>
    private static readonly Dictionary<CommandValues, UnboundNote> _unboundNotes = new()
    {
        // ── Reachable on the leader layer. Bound in every sense that matters
        //    to an operator; the registry row is just not where it lives. ──
        [CommandValues.ShowMemory] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Alt+M opens the memories dialog."),
        // Codex's words, approved by Noel 2026-12-19 (J4) (#1433): the menu
        // routes in these notes are checked
        // against NativeMenuBar by UnboundNoteRoutesTests; KeyManifest writes
        // each Detail into the key list the operator exports, so no task
        // number goes in one.
        // WORDING PLACEHOLDER (#362): these three, awaiting Codex.
        [CommandValues.ModeDIGU] = new(UnboundReason.LeaderLayer,
            "The JJ key, then M, opens the mode layer. Press D for digital USB."),
        [CommandValues.ModeDIGL] = new(UnboundReason.LeaderLayer,
            "The JJ key, then M, opens the mode layer. Press Shift+D for digital LSB."),
        [CommandValues.ToggleLoggingMode] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Ctrl+L enters or exits Logging mode."),
        [CommandValues.LogStats] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Alt+L speaks log statistics. In Logging mode the same command is on the "
            + "Log menu, Log Statistics."),
        // Sprint 44 Track J: plain F became the filter layer's door under the
        // four-tier grammar (#512, #515), and this readout moves inside the
        // layer, on its S key, with Track I. Until the layer lands the menu
        // is the only route, so the reason is honest for this build.
        [CommandValues.SpeakTXFilter] = new(UnboundReason.MenuOrDialog,
            "To hear the transmit filter, use Radio menu, Transmit, TX Filter, Read TX Filter. "
            + "The same item is available from Slice menu, Transmission, TX Filter, Read TX "
            + "Filter. The JJ key, then F, opens the filter layer. Press T, then S to hear the "
            + "transmit filter."),
        [CommandValues.ToggleMeterTonesGlobal] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Ctrl+T toggles meter tones."),
        [CommandValues.RepeatLastCw] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Alt+E re-sends recent CW notifications — E for echo. The flat chord "
            + "that would have mirrored the speech repeat on Ctrl+F4 is Ctrl+Shift+F4, "
            + "and that already focuses the CW send text box."),
        // #433. Leader-layer for the same reason: a global Ctrl+letter for
        // "copy the last thing said" would take a chord out of every dialog's
        // hands for a command used occasionally and deliberately.
        [CommandValues.CopyRecentMessage] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Ctrl+C copies what was just spoken. Ctrl+C alone belongs to "
            + "whatever control has focus, and taking it globally would break copying "
            + "out of every text box in the application."),
        [CommandValues.SpeakVersion] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Alt+V speaks the version, build type and build date. Alt rather than "
            + "bare V because V is volume mode, and V is the letter you reach for when you "
            + "want the Version. Help, About carries the same facts in full, including the "
            + "commit."),
        [CommandValues.RemoteAudio] = new(UnboundReason.LeaderLayer,
            "The JJ key, then A, opens the audio layer. Press Ctrl+P to turn PC audio on or off, "
            + "or press O to adjust its volume. The switch is also available from Audio menu, PC "
            + "Audio On/Off."),
        // Task #337 made this the unit toggle. The citation is HERE and not in
        // the Detail string below: KeyManifest writes every Detail verbatim
        // into the key list the operator exports from the Hotkey Editor, so a
        // task number in it lands in a file the operator reads and may share,
        // pointing into a register no reader can open. See task #389.
        [CommandValues.SmeterDBM] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, then Ctrl+S switches the S-meter between S-units and dBm. Your choice "
            + "is remembered for this radio. The same setting is Signal strength unit on the "
            + "Per-radio settings tab in Settings."),

        // ── Menu or dialog, deliberately. These open something; the thing they
        //    open is where the operator already goes. ──
        [CommandValues.AudioSetup] = new(UnboundReason.MenuOrDialog,
            "Audio Devices is where you choose which sound devices to use. Open Audio menu, "
            + "Audio Devices. The same item is available from Slice menu, Audio, Audio Devices."),
        [CommandValues.ATUMemories] = new(UnboundReason.MenuOrDialog,
            "Open Slice menu, Antenna, ATU Memories (on a radio with an antenna tuner)."),
        [CommandValues.Reboot] = new(UnboundReason.MenuOrDialog,
            "Radio menu, Reboot Radio (and Settings, Radio Setup, step 7). Deliberately NOT "
            + "on a chord: it interrupts everyone on a MultiFlex radio, and the confirmation "
            + "that names the other connected stations is the point of the slow route."),
        [CommandValues.TXControls] = new(UnboundReason.MenuOrDialog,
            "Opens the transmit-controls dialog. Its individual controls are what an operator "
            + "reaches for mid-QSO, and those have their own keys."),
        [CommandValues.LogFileName] = new(UnboundReason.MenuOrDialog,
            "Log file name is set from the logging surfaces, not mid-contact."),
        [CommandValues.LogMode] = new(UnboundReason.MenuOrDialog,
            "A log FIELD jump. The full log form is where these are filled in, and Tab reaches "
            + "them there; the lettered Alt chords cover the fields worth jumping to."),
        [CommandValues.LogRig] = new(UnboundReason.MenuOrDialog,
            "A log FIELD jump, as LogMode. Rig is usually constant for a session."),
        [CommandValues.LogAnt] = new(UnboundReason.MenuOrDialog,
            "A log FIELD jump, as LogMode. Antenna is usually constant for a session."),

        // ── Command Finder and Hotkey Editor only, on purpose. ──
        // Sprint 45 Track M (#617). Genuinely undecided rather than
        // deliberately keyless: the four-tier grammar makes a letter a design
        // decision — plain opens a layer, Shift jumps to a slice, Ctrl toggles
        // — and which one this deserves is Noel's, not a track's. Command
        // Finder reaches it today, the Hotkey Editor can bind it, and Status
        // has a permanent button that works with no radio, so nothing waits on
        // that decision.
        [CommandValues.ShowUndeliveredDetails] = new(UnboundReason.CommandFinderOnly,
            "Command Finder finds it, the Hotkey Editor can bind it to whatever you like, and "
            + "the Status dialog has a permanent button for it that works with no radio "
            + "connected. No default chord yet: Ctrl+J, U is the obvious candidate and is "
            + "Noel's to rule on."),
        // Sprint 45 Track IJK (#566). The Tools menu opens it and the Command
        // Finder finds it by alarm, temperature, voltage and warning; the
        // command exists so the OPERATOR can give it a key, which Noel ruled
        // 2026-09-22 and which a door row could not provide. No JJ key letter
        // is allocated here — that is #518 and Noel's.
        [CommandValues.OpenOperatorAlarms] = new(UnboundReason.MenuOrDialog,
            "Tools menu, Operator alarms. Command Finder finds it by alarm, temperature, voltage "
            + "or warning, and the Hotkey Editor can bind it; no default chord, because the JJ key "
            + "letter for alarms is Noel's to allocate."),
        // Check your audio Track B (#835). Home's Transmission group and
        // Settings, PTT, carry the box too; the Command Finder runs this
        // command and the Hotkey Editor can bind it a flat key.
        // #703 and #877. DRAFT wording: KeyManifest writes the Detail into the
        // key list the operator exports, so no task number goes in it.
        [CommandValues.ToggleVoxSendBox] = new(UnboundReason.LeaderLayer,
            "Ctrl+J, Ctrl+K turns on or off whether sends key the radio when VOX is on; K for key. "
            + "The same box is in Home's Transmission group, after VOX gain and delay, and in Settings, PTT."),
        [CommandValues.StartAudioCheck] = new(UnboundReason.CommandFinderOnly,
            "Starts the Audio Check. Ctrl+Enter does it from inside the Check Your Audio tool, which "
            + "is where you are when you want it, and Ctrl+J, Alt+C opens that window without "
            + "starting anything; a global chord that keys the transmitter from anywhere is "
            + "not something to hand out by default."),
        [CommandValues.GatherDebug] = new(UnboundReason.CommandFinderOnly,
            "Collects a debug snapshot. Settings, Diagnostics is the fuller route now — it "
            + "records sessions and builds problem-report bundles — so this stays available "
            + "without spending a chord."),
        [CommandValues.StartScan] = new(UnboundReason.CommandFinderOnly,
            "Starts or stops a scan. Ctrl+Z stops one and Ctrl+Shift+F2 resumes, which are the "
            + "two an operator needs in a hurry."),
        [CommandValues.SavedScan] = new(UnboundReason.CommandFinderOnly,
            "Runs a saved scan by name, which means choosing one — a picking act, not a chord."),

        // ── Reserved. The empty slot IS the decision. ──
        [CommandValues.AudioGainUp] = new(UnboundReason.Reserved,
            "The former modified Page Up audio shortcut is reserved. "
            + "Ctrl+Shift+Up raises the active slice's volume and announces the new level."),
        [CommandValues.AudioGainDown] = new(UnboundReason.Reserved,
            "The former modified Page Down audio shortcut is reserved. "
            + "Ctrl+Shift+Down lowers the active slice's volume and announces the new level."),
        [CommandValues.HeadphonesUp] = new(UnboundReason.Reserved,
            "Reserved with AudioGainUp. The level itself rides on Ctrl+J, V, H."),
        [CommandValues.HeadphonesDown] = new(UnboundReason.Reserved,
            "Reserved with AudioGainUp. The level itself rides on Ctrl+J, V, H."),
        [CommandValues.LineoutUp] = new(UnboundReason.Reserved,
            "Reserved with AudioGainUp. The level itself rides on Ctrl+J, V, L."),
        [CommandValues.LineoutDown] = new(UnboundReason.Reserved,
            "Reserved with AudioGainUp. The level itself rides on Ctrl+J, V, L."),

        // ── Shadowed: had a chord that never arrived. ──
        [CommandValues.MemoryScan] = new(UnboundReason.Shadowed,
            "Carried Ctrl+Shift+M for sprints and never once received it — the hard-wired "
            + "tuning-mode meta-command consumed the chord at window level first (QB Track H "
            + "shadow sweep, 2026-08-07), and the tuning-mode switch then owned it in the "
            + "registry. The tuning modes went on 2026-12-16, so Ctrl+Shift+M is free "
            + "again; whether Memory Scan gets it back is not ruled."),
        [CommandValues.SpeakFrequency] = new(UnboundReason.Shadowed,
            "Claimed Ctrl+Shift+F by design intent from Sprint 15 and never received it — "
            + "ToggleFreqReadout consumed it at window level (same 2026-08-07 sweep). The F "
            + "key on the Frequency field speaks the frequency, which is the working route."),

        // ── Retired: the feature is gone, the command is an apology. ──
        [CommandValues.CycleContinuous] = new(UnboundReason.Retired,
            "Answers 'This feature is no longer supported.' and nothing else. Still listed in "
            + "the Command Finder, which is worth someone's attention — but it must never be "
            + "given a key, and this note exists so nobody reads the blank slot as an "
            + "invitation. Reported by Sprint 32 Track G; removal is not a keyboard change."),
        [CommandValues.ShowMenus] = new(UnboundReason.Retired,
            "Answers 'Not available for this radio.' — a leftover from the multi-brand era "
            + "before the app became Flex-only. Same treatment as CycleContinuous."),

        // ── Vestigial: no command behind the row at all. ──
        [CommandValues.LogForm] = new(UnboundReason.Vestigial,
            "There is NO KeyTable entry for this id, so it has no handler, no description and "
            + "no Command Finder presence — this default-key row points at nothing. Found by "
            + "Sprint 32 Track G while annotating; left in place because deleting rows from "
            + "the default table interacts with saved-default reconciliation, which is a "
            + "config-migration change rather than a keyboard one."),
    };

    /// <summary>
    /// Why this command has no key, or null if it has one (or is not a
    /// registry command). Public so the Keys dialog, the exported key list and
    /// any future audit can show the reason rather than a blank.
    /// </summary>
    public static UnboundNote? GetUnboundNote(CommandValues id) =>
        _unboundNotes.TryGetValue(id, out var note) ? note : null;

    // ────────────────────────────────────────────────────────────────
    //  Default key bindings — scope-aware
    //
    //  Every `Keys.None` row carries a one-line reason tag; the full
    //  explanation lives in _unboundNotes above, and ValidateKeyBindings
    //  checks the two agree at startup.
    // ────────────────────────────────────────────────────────────────

    private readonly KeyDefType[] _defaultKeys =
    {
        // --- Global scope ---
        new(Keys.F1, CommandValues.ShowContextHelp, KeyScope.Global),
        new(Keys.F1 | Keys.Control, CommandValues.SpeakContextHelp, KeyScope.Global),
        new(Keys.F12, CommandValues.StopCW, KeyScope.Global),
        new(Keys.L | Keys.Control, CommandValues.StationLookup, KeyScope.Global),
        new(Keys.None, CommandValues.GatherDebug, KeyScope.Global), // unbound: CommandFinderOnly
        new(Keys.None, CommandValues.ShowUndeliveredDetails, KeyScope.Global), // unbound: CommandFinderOnly

        // --- Radio scope ---
        new(Keys.F2, CommandValues.ShowFreq, KeyScope.Radio),
        new(Keys.F | Keys.Control, CommandValues.SetFreq, KeyScope.Radio),
        new(Keys.None, CommandValues.ShowMemory, KeyScope.Radio), // unbound: LeaderLayer — Ctrl+J, Alt+M
        new(Keys.None, CommandValues.MemoryScan, KeyScope.Radio), // unbound: Shadowed
        new(Keys.None, CommandValues.SmeterDBM, KeyScope.Radio), // unbound: LeaderLayer — Ctrl+J, Ctrl+S
        new(Keys.S | Keys.Control, CommandValues.ReadSMeter, KeyScope.Radio),
        new(Keys.M | Keys.Control | Keys.Alt, CommandValues.ToggleMeterTones, KeyScope.Radio),
        new(Keys.P | Keys.Control | Keys.Alt, CommandValues.CycleMeterPreset, KeyScope.Radio),
        new(Keys.V | Keys.Control | Keys.Alt, CommandValues.SpeakMeters, KeyScope.Radio),
        new(Keys.None, CommandValues.CycleContinuous, KeyScope.Radio), // unbound: Retired — never bind this
        new(Keys.None, CommandValues.LogForm, KeyScope.Radio), // unbound: Vestigial — no KeyTable entry behind it
        new(Keys.C | Keys.Control | Keys.Shift, CommandValues.ClearRIT, KeyScope.Radio),
        new(Keys.None, CommandValues.StartScan, KeyScope.Radio), // unbound: CommandFinderOnly
        new(Keys.X | Keys.Alt | Keys.Shift, CommandValues.ArCluster, KeyScope.Radio),
        new(Keys.R | Keys.Control | Keys.Alt, CommandValues.ReverseBeacon, KeyScope.Radio),
        new(Keys.P | Keys.Control, CommandValues.DoPanning, KeyScope.Radio),
        new(Keys.None, CommandValues.SavedScan, KeyScope.Radio), // unbound: CommandFinderOnly
        new(Keys.Z | Keys.Control, CommandValues.StopScan, KeyScope.Radio),
        new(Keys.None, CommandValues.ShowMenus, KeyScope.Radio), // unbound: Retired — never bind this
        // The six RESERVED audio-gain slots. Read the AudioGainUp note in
        // _unboundNotes before claiming any of them — the empty slot is the
        // decision, not an oversight.
        new(Keys.None, CommandValues.AudioGainUp, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.AudioGainDown, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.HeadphonesUp, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.HeadphonesDown, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.LineoutUp, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.LineoutDown, KeyScope.Radio), // unbound: Reserved
        new(Keys.None, CommandValues.RemoteAudio, KeyScope.Radio), // unbound: LeaderLayer — Ctrl+J, A, then Ctrl+P
        new(Keys.None, CommandValues.AudioSetup, KeyScope.Radio), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.ATUMemories, KeyScope.Radio), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.Reboot, KeyScope.Radio), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.TXControls, KeyScope.Radio), // unbound: MenuOrDialog

        // Band jumps
        new(Keys.F3, CommandValues.BandJump160, KeyScope.Radio),
        new(Keys.F4, CommandValues.BandJump80, KeyScope.Radio),
        new(Keys.F5, CommandValues.BandJump40, KeyScope.Radio),
        new(Keys.F6, CommandValues.BandJump20, KeyScope.Radio),
        new(Keys.F7, CommandValues.BandJump15, KeyScope.Radio),
        new(Keys.F8, CommandValues.BandJump10, KeyScope.Radio),
        new(Keys.F9, CommandValues.BandJump6, KeyScope.Radio),
        new(Keys.F3 | Keys.Shift, CommandValues.BandJump60, KeyScope.Radio),
        new(Keys.F4 | Keys.Shift, CommandValues.BandJump30, KeyScope.Radio),
        new(Keys.F5 | Keys.Shift, CommandValues.BandJump17, KeyScope.Radio),
        new(Keys.F6 | Keys.Shift, CommandValues.BandJump12, KeyScope.Radio),
        new(Keys.Up | Keys.Alt, CommandValues.BandUp, KeyScope.Radio),
        new(Keys.Down | Keys.Alt, CommandValues.BandDown, KeyScope.Radio),
        // Tuning by step (#703, #877; J4, Noel 2026-11-09 20:40): across the
        // main window, yielding where the arrows change the focused thing's
        // own value (TuningChordYield, asked in DoCommand). Radio scope, so
        // Logging mode and dialogs are untouched.
        new(Keys.Up | Keys.Control, CommandValues.TuneCoarseUp, KeyScope.Radio),
        new(Keys.Down | Keys.Control, CommandValues.TuneCoarseDown, KeyScope.Radio),
        new(Keys.Up | Keys.Shift, CommandValues.TuneFineUp, KeyScope.Radio),
        new(Keys.Down | Keys.Shift, CommandValues.TuneFineDown, KeyScope.Radio),
        // The active slice's volume and pan (#1377; Noel, 2026-12-11 12:35
        // and 12:39), whatever the slice-row arrow settings say. Left to a
        // text box by TuningChordYield, so Ctrl+Shift+Left and Right still
        // select by word wherever text is edited.
        new(Keys.Up | Keys.Control | Keys.Shift, CommandValues.SliceVolumeUp, KeyScope.Radio),
        new(Keys.Down | Keys.Control | Keys.Shift, CommandValues.SliceVolumeDown, KeyScope.Radio),
        new(Keys.Left | Keys.Control | Keys.Shift, CommandValues.SlicePanLeft, KeyScope.Radio),
        new(Keys.Right | Keys.Control | Keys.Shift, CommandValues.SlicePanRight, KeyScope.Radio),

        // Mode switching
        new(Keys.M | Keys.Alt, CommandValues.ModeNext, KeyScope.Radio),
        new(Keys.M | Keys.Alt | Keys.Shift, CommandValues.ModePrev, KeyScope.Radio),
        // Alt+Shift since 4.3, not plain Alt (#362, ruled by Noel 2026-12-27):
        // Alt and a letter is how Windows opens a menu, so Alt+F set FM on an
        // operator who wanted the menu bar. The old keys are in _movedDefaults.
        new(Keys.U | Keys.Alt | Keys.Shift, CommandValues.ModeUSB, KeyScope.Radio),
        new(Keys.L | Keys.Alt | Keys.Shift, CommandValues.ModeLSB, KeyScope.Radio),
        new(Keys.C | Keys.Alt | Keys.Shift, CommandValues.ModeCW, KeyScope.Radio),
        new(Keys.A | Keys.Alt | Keys.Shift, CommandValues.ModeAM, KeyScope.Radio),
        new(Keys.F | Keys.Alt | Keys.Shift, CommandValues.ModeFM, KeyScope.Radio),
        new(Keys.None, CommandValues.ModeDIGU, KeyScope.Radio), // unbound: LeaderLayer — Ctrl+J, M, then D
        new(Keys.None, CommandValues.ModeDIGL, KeyScope.Radio), // unbound: LeaderLayer — Ctrl+J, M, then Shift+D
        new(Keys.Z | Keys.Alt, CommandValues.CWZeroBeat, KeyScope.Radio),

        // Routing
        new(Keys.F2 | Keys.Control | Keys.Shift, CommandValues.ResumeTheScan, KeyScope.Radio),
        new(Keys.F3 | Keys.Control | Keys.Shift, CommandValues.ShowReceived, KeyScope.Radio),
        new(Keys.F4 | Keys.Control | Keys.Shift, CommandValues.ShowSend, KeyScope.Radio),
        new(Keys.F5 | Keys.Control | Keys.Shift, CommandValues.ShowSendDirect, KeyScope.Radio),

        // --- Logging scope ---
        new(Keys.C | Keys.Alt, CommandValues.LogCall, KeyScope.Logging),
        new(Keys.T | Keys.Alt, CommandValues.LogHisRST, KeyScope.Logging),
        new(Keys.R | Keys.Alt, CommandValues.LogMyRST, KeyScope.Logging),
        new(Keys.N | Keys.Alt, CommandValues.LogHandle, KeyScope.Logging),
        new(Keys.Q | Keys.Alt, CommandValues.LogQTH, KeyScope.Logging),
        new(Keys.S | Keys.Alt, CommandValues.LogState, KeyScope.Logging),
        new(Keys.G | Keys.Alt, CommandValues.LogGrid, KeyScope.Logging),
        new(Keys.E | Keys.Alt, CommandValues.LogComments, KeyScope.Logging),
        new(Keys.D | Keys.Alt, CommandValues.LogDateTime, KeyScope.Logging),
        new(Keys.W | Keys.Control, CommandValues.LogFinalize, KeyScope.Logging),
        new(Keys.N | Keys.Control, CommandValues.NewLogEntry, KeyScope.Logging),
        new(Keys.None, CommandValues.LogFileName, KeyScope.Logging), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.LogMode, KeyScope.Logging), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.LogRig, KeyScope.Logging), // unbound: MenuOrDialog
        new(Keys.None, CommandValues.LogAnt, KeyScope.Logging), // unbound: MenuOrDialog
        new(Keys.F | Keys.Control | Keys.Shift, CommandValues.SearchLog, KeyScope.Logging),
        new(Keys.None, CommandValues.LogStats, KeyScope.Logging), // unbound: LeaderLayer — Ctrl+J, Alt+L
        new(Keys.F6, CommandValues.LogPaneSwitchF6, KeyScope.Logging),
        new(Keys.N | Keys.Control | Keys.Shift, CommandValues.LogCharacteristicsDialog, KeyScope.Logging),
        new(Keys.L | Keys.Control | Keys.Alt, CommandValues.LogOpenFullForm, KeyScope.Logging),

        // --- Back to Global ---
        new(Keys.Oem2 | Keys.Control, CommandValues.ContextHelp, KeyScope.Global),
        new(Keys.S | Keys.Control | Keys.Shift, CommandValues.SpeakStatus, KeyScope.Global),
        new(Keys.S | Keys.Control | Keys.Alt, CommandValues.ShowStatusDialog, KeyScope.Global),
        new(Keys.S | Keys.Alt | Keys.Shift, CommandValues.SpeakTxStatus, KeyScope.Global),

        // TX Filter
        new(Keys.OemOpenBrackets | Keys.Control | Keys.Shift, CommandValues.TXFilterLowDown, KeyScope.Radio),
        new(Keys.OemCloseBrackets | Keys.Control | Keys.Shift, CommandValues.TXFilterLowUp, KeyScope.Radio),
        new(Keys.OemOpenBrackets | Keys.Control | Keys.Alt, CommandValues.TXFilterHighDown, KeyScope.Radio),
        new(Keys.OemCloseBrackets | Keys.Control | Keys.Alt, CommandValues.TXFilterHighUp, KeyScope.Radio),
        new(Keys.None, CommandValues.SpeakTXFilter, KeyScope.Radio), // unbound: MenuOrDialog — Radio menu, Read TX Filter; the JJ key F chord is the filter layer's door now

        // Audio Workshop, Tune, ATU, Meters
        new(Keys.W | Keys.Control | Keys.Shift, CommandValues.OpenAudioWorkshop, KeyScope.Global),
        new(Keys.None, CommandValues.OpenOperatorAlarms, KeyScope.Global), // unbound: MenuOrDialog — Tools menu, Operator alarms
        new(Keys.None, CommandValues.StartAudioCheck, KeyScope.Radio), // unbound: CommandFinderOnly
        new(Keys.None, CommandValues.ToggleVoxSendBox, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Ctrl+K
        new(Keys.T | Keys.Control | Keys.Shift, CommandValues.TuneToggle, KeyScope.Radio),
        new(Keys.T | Keys.Control, CommandValues.ATUTune, KeyScope.Radio),
        new(Keys.M | Keys.Control, CommandValues.ToggleMeters, KeyScope.Global),

        // 60m channels
        new(Keys.Up | Keys.Alt | Keys.Shift, CommandValues.SixtyMeterChannelUp, KeyScope.Radio),
        new(Keys.Down | Keys.Alt | Keys.Shift, CommandValues.SixtyMeterChannelDown, KeyScope.Radio),

        // ScreenFields expanders
        new(Keys.N | Keys.Control | Keys.Shift, CommandValues.ToggleDspExpander, KeyScope.Radio),
        new(Keys.U | Keys.Control | Keys.Shift, CommandValues.ToggleAudioExpander, KeyScope.Radio),
        new(Keys.R | Keys.Control | Keys.Shift, CommandValues.ToggleReceiverExpander, KeyScope.Radio),
        new(Keys.X | Keys.Control | Keys.Shift, CommandValues.ToggleTransmissionExpander, KeyScope.Radio),
        new(Keys.A | Keys.Control | Keys.Shift, CommandValues.ToggleAntennaExpander, KeyScope.Radio),
        new(Keys.B | Keys.Control | Keys.Shift, CommandValues.ToggleBrailleStatus, KeyScope.Global),

        // ToggleFreqReadout owns Ctrl+Shift+F in the registry (Radio scope;
        // co-binds with SearchLog in Logging scope, non-conflicting because
        // the modes are mutually exclusive) — which is why SpeakFrequency,
        // which claimed that chord on paper, is Shadowed. Full story in
        // _unboundNotes.
        new(Keys.None, CommandValues.SpeakFrequency, KeyScope.Radio), // unbound: Shadowed
        new(Keys.F4 | Keys.Control, CommandValues.RepeatLastMessage, KeyScope.Global),
        // #433: forward on the ADJACENT key, so the pair reads left-to-right as
        // back-then-forward. Ctrl+F3 / Ctrl+F4 would have given the identical
        // ergonomics while reversing a documented, shipped binding.
        new(Keys.F5 | Keys.Control, CommandValues.RepeatNextMessage, KeyScope.Global),
        new(Keys.None, CommandValues.CopyRecentMessage, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Ctrl+C
        new(Keys.None, CommandValues.RepeatLastCw, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Alt+E
        new(Keys.None, CommandValues.SpeakVersion, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Alt+V

        // Former hard-wired meta-commands (QB Track H, 2026-08-07) — same
        // chords they always had, now registry-owned and visible.
        new(Keys.None, CommandValues.ToggleLoggingMode, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Ctrl+L
        new(Keys.F | Keys.Control | Keys.Shift, CommandValues.ToggleFreqReadout, KeyScope.Radio),
        new(Keys.F | Keys.Control | Keys.Alt, CommandValues.SpeakRXFilter, KeyScope.Radio),

        // Verbosity (Sprint 24 Phase 6)
        new(Keys.V | Keys.Control | Keys.Shift, CommandValues.CycleVerbosity, KeyScope.Global),
        new(Keys.None, CommandValues.ToggleMeterTonesGlobal, KeyScope.Global), // unbound: LeaderLayer — Ctrl+J, Ctrl+T

        // Slice (Sprint 24 Phase 8)
        // Shift+M mute-all / Shift+Comma release-all — multi-slice universal
        // Home actions added 2026-04-24 as test findings from Don's F2+M bug.
        // The older Shift+M = MuteSlice (single-slice) binding was removed;
        // plain M still mutes the active slice from any JJ Flexible Home field,
        // and "Mute Slice" stays available in Command Finder.
        new(Keys.M | Keys.Shift, CommandValues.MuteAllSlices, KeyScope.Radio),
        new(Keys.Oemcomma | Keys.Shift, CommandValues.ReleaseAllExtraSlices, KeyScope.Radio),

        // The JJ key chords remain alongside the recorder's flat F11 family.
        new(Keys.F11, CommandValues.RecordActiveSlice, KeyScope.Radio),
        new(Keys.F11 | Keys.Control, CommandValues.PlayActiveSlice, KeyScope.Radio),
        new(Keys.F11 | Keys.Alt, CommandValues.RecordToFile, KeyScope.Global),
        new(Keys.F11 | Keys.Control | Keys.Alt, CommandValues.PlayFromComputer, KeyScope.Global),
        // Tape Deck track 4: the recordings dialog joins the F11 family, on the
        // one F11 form still free (Noel, 2026-10-24 15:49: "I'd make the hotkey
        // for the dialog ctrl+alt+shift+f11"). Shift+F11 alone stays NVDA's.
        new(Keys.F11 | Keys.Control | Keys.Alt | Keys.Shift, CommandValues.OpenRecordedQsos, KeyScope.Global),
        // Unified takes (#864): Play takes' flat key, ruled by Noel 2026-11-07
        // (C17): Alt+Shift+T, beside the chord Ctrl+J, Alt+T. T for takes.
        new(Keys.T | Keys.Alt | Keys.Shift, CommandValues.OpenPlayTakes, KeyScope.Global),
    };

    // ────────────────────────────────────────────────────────────────
    //  Dictionaries
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Dictionary to access the key table using a key.
    /// Each key maps to a list of KeyTableEntry entries (one per scope).
    /// </summary>
    public Dictionary<Keys, List<KeyTableEntry>> KeyDictionary = null!;

    /// <summary>
    /// Dictionary to access the key table using a CommandValues.
    /// </summary>
    private Dictionary<CommandValues, KeyTableEntry> _keydefDictionary = null!;

    // ── CW message tracking ──
    private KeyDefType[]? _cwMessageDefs;

    // ────────────────────────────────────────────────────────────────
    //  Dictionary operations
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Add to the key dictionary. Rejects duplicate scope on same key.
    /// </summary>
    public bool AddToKeyDictionary(KeyTableEntry item)
    {
        Keys k = item.KeyDef.Key;
        if (k == Keys.None) return false;

        if (!KeyDictionary.TryGetValue(k, out var entries))
        {
            entries = new List<KeyTableEntry>();
            KeyDictionary.Add(k, entries);
        }
        else
        {
            // Reject duplicate scope on same key.
            foreach (var existing in entries)
            {
                if (existing.Scope == item.Scope) return false;
            }
        }

        entries.Add(item);
        return true;
    }

    /// <summary>
    /// Check if the given scope matches the current ActiveUIMode.
    ///   The radio keys (0) match: Global, Radio
    ///   Logging mode (2) matches: Global, Logging
    /// One radio state since the tuning modes went (#1430); Logging keeps 2.
    /// </summary>
    private bool ScopeMatchesMode(KeyScope scope)
    {
        bool logging = _context.GetActiveUIMode() == 2;
        return scope switch
        {
            KeyScope.Global => true,
            KeyScope.Radio => !logging,
            KeyScope.Logging => logging,
            _ => false
        };
    }

    /// <summary>
    /// Look for a defined key, resolved by current scope.
    /// </summary>
    public KeyTableEntry? Lookup(Keys k)
    {
        if (!KeyDictionary.TryGetValue(k, out var entries))
            return null;

        if (entries.Count == 1)
        {
            // Single entry: check scope match.
            return ScopeMatchesMode(entries[0].Scope) ? entries[0] : null;
        }

        // Multiple entries: find exact scope match first, then Global fallback.
        KeyTableEntry? globalFallback = null;
        foreach (var item in entries)
        {
            if (!ScopeMatchesMode(item.Scope)) continue;
            if (item.Scope != KeyScope.Global)
            {
                // Scoped match wins over Global (more specific). In the
                // DEFAULT table this pairing never exists (the validator
                // treats Global + anything as a conflict), so a scoped entry
                // sharing a chord with a Global one means a user keymap put
                // it there — and the Global command is now unreachable in
                // this mode. Trace it so the next Ctrl+Shift+W-style shadow
                // hunt starts from evidence, not archaeology. (2026-08-07:
                // a stale SmeterDBM binding shadowed OpenAudioWorkshop.)
                foreach (var other in entries)
                {
                    if (other.Scope == KeyScope.Global)
                    {
                        _context.Trace($"Lookup: {k} scoped {item.KeyDef.Id} ({item.Scope}) shadows Global {other.KeyDef.Id}");
                        break;
                    }
                }
                return item;
            }
            globalFallback = item;
        }

        return globalFallback;
    }

    /// <summary>
    /// Get all KeyTableEntry entries across all keys (flattened).
    /// </summary>
    public IEnumerable<KeyTableEntry> AllKeyDictionaryEntries()
    {
        var result = new List<KeyTableEntry>();
        foreach (var entries in KeyDictionary.Values)
            result.AddRange(entries);
        return result;
    }

    /// <summary>
    /// Add to the CommandValue dictionary if not already added.
    /// </summary>
    public bool AddToKeydefDictionary(KeyTableEntry item)
    {
        CommandValues k = item.KeyDef.Id;
        if (Lookup(k) != null) return false;
        _keydefDictionary.Add(k, item);
        return true;
    }

    /// <summary>
    /// Look for a defined CommandValue.
    /// </summary>
    public KeyTableEntry? Lookup(CommandValues k)
    {
        _keydefDictionary.TryGetValue(k, out var rv);
        return rv;
    }

    // ────────────────────────────────────────────────────────────────
    //  Setup and construction
    // ────────────────────────────────────────────────────────────────

    private void SetupData()
    {
        KeyDictionary = new Dictionary<Keys, List<KeyTableEntry>>();
        _keydefDictionary = new Dictionary<CommandValues, KeyTableEntry>();
        foreach (var k in KeyTable)
        {
            _keydefDictionary.Add(k.KeyDef.Id, k);
        }
    }

    /// <summary>
    /// Load the key definitions.
    /// </summary>
    public KeyCommands(KeyCommandContext context)
    {
        _context = context;
        HostedAwayFromHome = HostedAwayFromHomeNow;
        _context.Trace("KeyCommands new()");
        BuildKeyTable();
        SetupData();
        InstallGlobalWindowRouting();

        Stream? cfgFile = null;
        try
        {
            cfgFile = File.Open(KeyConfigType_V1.PathName, FileMode.Open);
        }
        catch (Exception)
        {
            // No key file or error — create one with defaults.
            KeyTableToDefault(true);
            ValidateKeyBindings();
            cfgFile?.Dispose();
            return;
        }

        // Read any customizations.
        KeyTableToDefault(false); // Put default keys into key table.
        var xs = new XmlSerializer(typeof(KeyConfigType_V1));
        try
        {
            var kData = (KeyConfigType_V1)xs.Deserialize(cfgFile)!;
            cfgFile.Close();

            // Pre-v5 configs: force reset (one-time migration to per-key tracking).
            if (kData.Version < 5)
            {
                _context.Trace("KeyCommands: config version " + kData.Version + " < 5, resetting to defaults");
                KeyTableToDefault(true);
                return;
            }

            // Before ANY of it is applied: has this map slipped onto the wrong
            // commands? A file written before 2026-08-18 is in the old
            // positional numbering, so 22 bindings load against the command one
            // number below where they belong. SmartMergeDefaults cannot see it
            // — it only acts when a default was REMOVED, and here every current
            // default is a real present key, so its branch never runs. See
            // Radios/KeyMapIntegrity.cs and task #209.
            // A map saved before the one tuning model can carry the retired
            // Classic and Modern scopes, read as Radio by KeyDefType. Settle
            // the rows those two modes used to keep apart before anything
            // else reads the map (#1430). A load that needed no settling is
            // read and left as it was. One that chose between two rows writes
            // the settled map once, below: the choice rests on the retired
            // tuning mode in the default operator's file, which the next
            // ordinary operator save drops, so left unwritten the same key
            // could run a different command after a restart (repair round 2).
            int writesBeforeLoad = _writeCount;
            kData.Items = RetiredKeyScopes.Settle(kData.Items!,
                () => _context.GetRetiredTuningMode(),
                id => Lookup(id) != null,
                id => GetDefaultKey(id)?.Key ?? Keys.None,
                (a, b) => ScopesCollide(EffectiveScopeOf(a), EffectiveScopeOf(b)),
                msg => Tracing.TraceLine(msg, System.Diagnostics.TraceLevel.Warning),
                out bool settledOldModes);

            bool repairedCleanly = RepairSlippedKeyMap(kData.Items);

            // v5+: Load saved bindings, then smart-merge changed defaults.
            SetValues(kData.Items!, KeyTypes.AllKeys, false);
            if (kData.Version < 6) RecordOldDefaults(kData.Items!);
            SmartMergeDefaults(kData.Items!);
            MergeNewDefaults(kData.Items!);

            // Persist a CLEAN repair, so the file on disk is healed rather
            // than re-repaired on every launch (#209, Sprint 35 Track E).
            // Written HERE and not inside RepairSlippedKeyMap: at that point
            // the key table still holds defaults (SetValues has not run), so
            // a Write there would discard every customisation in the file.
            // Only after the merges is the table the truth worth persisting.
            //
            // Only when NOTHING was customised. Write() stamps every entry's
            // SavedDefaultKey with the current default, which would convert a
            // left-alone customised-but-slipped entry into what reads as a
            // deliberate customisation of the wrong command — destroying the
            // one piece of evidence a support conversation about "my key does
            // the wrong thing" would need. When customisations exist the file
            // stays untouched, the Error-level trace re-fires each launch,
            // and that is the record surviving on purpose.
            if (repairedCleanly)
            {
                if (Write())
                    Tracing.TraceLine("KeyCommands: repaired key map persisted — the file on disk"
                        + " is healed and the repair will not need to run again.",
                        System.Diagnostics.TraceLevel.Error);
            }

            // The settled old-mode map, written once so the choice no longer
            // depends on the operator file. Every write above already carries
            // the settled rows, so only a load that wrote nothing writes here.
            if (settledOldModes && _writeCount == writesBeforeLoad)
            {
                if (Write())
                    Tracing.TraceLine("KeyCommands: the settled key map is saved under current scopes;"
                        + " the same keys run the same commands from now on.",
                        System.Diagnostics.TraceLevel.Warning);
            }
        }
        catch (Exception ex)
        {
            _context.Trace("KeyCommands new:" + ex.Message);
            // See if it's an old format file.
            var oldxs = new XmlSerializer(typeof(KeyConfigData));
            try
            {
                cfgFile.Close();
                cfgFile = File.Open(KeyConfigType_V1.PathName, FileMode.Open);
                var oldkData = (KeyConfigData)oldxs.Deserialize(cfgFile)!;
                cfgFile.Close();
                // oldkData.Items is in CommandValues order.
                var newDefs = new KeyDefType[oldkData.Items!.Length];
                for (int i = 0; i < newDefs.Length; i++)
                    newDefs[i] = new KeyDefType(oldkData.Items[i], (CommandValues)i);
                // This reformats the keydefs file.
                SetValues(newDefs, KeyTypes.AllKeys, true);
                MergeNewDefaults();
            }
            catch (Exception ex2)
            {
                // Unknown format — create a valid keydefs file.
                KeyTableToDefault(true);
                _context.Trace("KeyCommands old format error:" + ex2.Message);
            }
            finally
            {
                cfgFile?.Close();
                cfgFile?.Dispose();
            }
        }
        finally
        {
            cfgFile?.Close();
            cfgFile?.Dispose();
        }

        ValidateKeyBindings();
    }

    /// <summary>
    /// Constructor for testing / default-only scenarios.
    /// </summary>
    public KeyCommands(KeyCommandContext context, bool setDefault)
    {
        _context = context;
        HostedAwayFromHome = HostedAwayFromHomeNow;
        _context.Trace("KeyCommands new(" + setDefault + ")");
        BuildKeyTable();
        SetupData();
        if (setDefault)
            KeyTableToDefault(false);
    }

    // ────────────────────────────────────────────────────────────────
    //  Config persistence
    // ────────────────────────────────────────────────────────────────

    /// <summary>How many times this map has been written; a load compares it.</summary>
    private int _writeCount;

    private bool Write()
    {
        _writeCount++;
        _context.Trace("KeyCommands write");
        Stream? cfgFile = null;
        try
        {
            cfgFile = File.Open(KeyConfigType_V1.PathName, FileMode.Create);
        }
        catch (Exception ex)
        {
            _context.Trace("KeyCommands write error:" + ex.Message);
            cfgFile?.Dispose();
            return false;
        }

        bool rv;
        var ktbl = CurrentKeys();
        var kData = new KeyConfigType_V1(ktbl.Length - 1)
        {
            Version = KeyConfigVersion
        };
        for (int i = 0; i < ktbl.Length; i++)
        {
            kData.Items![i] = ktbl[i].KeyDef;
            // Store current default key alongside user's key for per-key smart merge on load.
            var defKey = GetDefaultKey(ktbl[i].KeyDef.Id);
            if (defKey != null)
                kData.Items[i].SavedDefaultKey = defKey.Key;
        }

        var xs = new XmlSerializer(typeof(KeyConfigType_V1));
        try
        {
            xs.Serialize(cfgFile, kData);
            rv = true;
        }
        catch (Exception ex)
        {
            _context.Trace("KeyCommands write serialize error:" + ex.Message);
            rv = false;
        }
        finally
        {
            cfgFile.Close();
            cfgFile.Dispose();
        }

        return rv;
    }

    // ────────────────────────────────────────────────────────────────
    //  Key table defaults and merging
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Set/reset the key table to the default values.
    /// </summary>
    public void KeyTableToDefault(bool save)
    {
        _context.Trace("keyTableToDefault(" + save + ")");
        SetValues(_defaultKeys, KeyTypes.AllKeys, save);
    }

    /// <summary>
    /// Set key values for the commands. If CW messages are present,
    /// UpdateCWText() must be called after this.
    /// </summary>
    public void SetValues(KeyDefType[] defs, KeyTypes mask, bool wrt)
    {
        _context.Trace("SetValues:" + mask + " " + wrt);
        if (mask == KeyTypes.AllKeys)
        {
            KeyDictionary.Clear();
        }
        else
        {
            // Only clear the desired values to be replaced.
            var delCol = new List<KeyTableEntry>();
            foreach (var entries in KeyDictionary.Values)
            {
                foreach (var item in entries)
                {
                    if ((item.KeyType & mask) == item.KeyType)
                        delCol.Add(item);
                }
            }

            foreach (var item in delCol)
            {
                if (KeyDictionary.TryGetValue(item.KeyDef.Key, out var entries))
                {
                    entries.Remove(item);
                    if (entries.Count == 0) KeyDictionary.Remove(item.KeyDef.Key);
                }
            }
        }

        // Now add in the keys.
        bool restoredDefaults = false;
        foreach (var def in defs)
        {
            var t = Lookup(def.Id);
            if (t != null)
            {
                var effectiveScope = EffectiveScopeOf(def);
                var effectiveKey = def.Key;
                var builtIn = GetDefaultKey(def.Id);

                // BUG-014: repair an empty row unless a moved default
                // was explicitly unbound before or after migration.
                // Not when another row live beside it already holds that key
                // (#1430, repair round 2): putting the default back there makes
                // the table advertise and save two commands on one key while
                // the dispatch map, which refuses the second, runs only one.
                // A key the operator gave to another command, a row a settled
                // old key map left with no key, a key taken in the Keys editor:
                // the holder keeps it and this command stays unbound.
                if (effectiveKey == Keys.None && !ExplicitlyUnbound(def) && builtIn != null && builtIn.Key != Keys.None)
                {
                    var holder = HolderBeside(builtIn.Key, effectiveScope, def.Id, defs);
                    if (holder != null)
                    {
                        _context.Trace("KeyCommands: " + def.Id + " has no key and its built-in key "
                            + builtIn.Key + " is held by " + holder + "; it stays unbound.");
                    }
                    else
                    {
                        effectiveKey = builtIn.Key;
                        restoredDefaults = true;
                        _context.Trace("SetValues:restored default key for " + def.Id + " = " + effectiveKey);
                    }
                }

                t.KeyDef.Key = effectiveKey;
                t.KeyDef.Scope = effectiveScope;
                t.Scope = effectiveScope;
                AddToKeyDictionary(t);
            }
            // else: probably an old format KeyDefs file with a deprecated command.
        }

        if (wrt || restoredDefaults)
            Write();
    }

    /// <summary>
    /// The scope a saved row loads under. Migrates legacy KeyDefs.xml: a key
    /// saved without scope info deserializes as Global (the field default), so
    /// when the command's built-in default scope is NOT Global, the built-in
    /// scope is honoured.
    /// </summary>
    private KeyScope EffectiveScopeOf(KeyDefType def)
    {
        if (def.Scope == KeyScope.Global)
        {
            var builtIn = GetDefaultKey(def.Id);
            if (builtIn != null && builtIn.Scope != KeyScope.Global)
                return builtIn.Scope;
        }
        return def.Scope;
    }

    /// <summary>
    /// The command already holding <paramref name="key"/> in a scope live
    /// beside <paramref name="scope"/>: one in the dispatch map, or a row of
    /// <paramref name="defs"/> that will load onto it. Null when it is free.
    /// </summary>
    private CommandValues? HolderBeside(Keys key, KeyScope scope, CommandValues forId, KeyDefType[] defs)
    {
        if (KeyDictionary.TryGetValue(key, out var entries))
        {
            foreach (var e in entries)
            {
                if (e.KeyDef.Id != forId && ScopesCollide(scope, e.Scope))
                    return e.KeyDef.Id;
            }
        }
        foreach (var other in defs)
        {
            if (other == null || other.Id == forId || other.Key != key) continue;
            if (Lookup(other.Id) == null) continue;
            if (ScopesCollide(scope, EffectiveScopeOf(other)))
                return other.Id;
        }
        return null;
    }

    /// <summary>
    /// Get the default KeyDefType for a given command.
    /// Used by the Reset button in DefineCommands.
    /// </summary>
    /// <summary>
    /// Correct a key map whose bindings slipped onto the wrong commands, and
    /// say loudly that it happened. Silent to the operator; loud in the trace.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only bindings the operator never customised are touched. A slipped entry
    /// carries the previous command's key AND that command's recorded default,
    /// so <c>Key == SavedDefaultKey</c> proves it was never chosen by anyone —
    /// it is a default, merely the wrong command's default, and replacing it
    /// with the right one loses nothing. Where the two differ the operator did
    /// pick that key, and only they know what they meant by it, so those are
    /// named in the trace and left exactly as they are.
    /// </para>
    /// <para>
    /// <b>Both Key and SavedDefaultKey are rewritten</b>, not just Key. Leaving
    /// the stale SavedDefaultKey behind would make the entry read as
    /// <c>Key != SavedDefaultKey</c> — an explicit customisation — to
    /// SmartMergeDefaults immediately afterwards, which is the opposite of what
    /// just happened.
    /// </para>
    /// <para>
    /// Noel's call, 2026-08-24, and the reason nothing is spoken: the operator
    /// cannot act on this and has lost nothing, so an announcement would only
    /// alarm. The trace carries it at Error level so it survives the Normal
    /// detail a real session runs at — "just in case it falls over."
    /// </para>
    /// </remarks>
    /// <returns>
    /// True when the repair fixed at least one binding AND touched nothing the
    /// operator customised — the caller persists that state once the merges
    /// finish, so the file heals instead of being re-repaired every launch.
    /// False otherwise, including the customised case, where the unwritten
    /// file IS the evidence and must stay as it is.
    /// </returns>
    private bool RepairSlippedKeyMap(KeyDefType[]? items)
    {
        if (items == null) return false;

        var saved = new List<KeyMapIntegrity.SavedBinding>(items.Length);
        foreach (var it in items)
        {
            if (it != null)
                saved.Add(new KeyMapIntegrity.SavedBinding((int)it.Id, it.Key, it.SavedDefaultKey));
        }

        var verdict = KeyMapIntegrity.Check(
            saved, id => GetDefaultKey((CommandValues)id)?.Key ?? Keys.None);

        if (!verdict.LooksShifted)
        {
            _context.Trace("KeyCommands: " + verdict.Describe());
            return false;
        }

        Tracing.TraceLine("KeyCommands: " + verdict.Describe(), System.Diagnostics.TraceLevel.Error);

        var toFix = new HashSet<int>(verdict.RepairableIds);
        int fixedCount = 0;
        foreach (var it in items)
        {
            if (it == null || !toFix.Contains((int)it.Id)) continue;
            var correct = GetDefaultKey(it.Id);
            if (correct == null) continue;   // no default to restore — leave it

            Tracing.TraceLine("KeyCommands:repaired " + it.Id + " " + it.Key
                + " -> " + correct.Key + " (was the default of the command one number below)",
                System.Diagnostics.TraceLevel.Error);
            it.Key = correct.Key;
            it.SavedDefaultKey = correct.Key;
            fixedCount++;
        }

        foreach (int id in verdict.CustomisedIds)
        {
            Tracing.TraceLine("KeyCommands: id " + id + " slipped but carries a key the operator chose"
                + " — left alone, it may now be on the wrong command", System.Diagnostics.TraceLevel.Error);
        }

        Tracing.TraceLine("KeyCommands: repaired " + fixedCount + " slipped binding(s), left "
            + verdict.CustomisedIds.Count + " customised one(s) alone. Nothing was spoken;"
            + " the operator lost no binding they chose.", System.Diagnostics.TraceLevel.Error);

        if (verdict.CustomisedIds.Count > 0)
        {
            Tracing.TraceLine("KeyCommands: file left unwritten so the slipped-but-customised"
                + " evidence survives; this repair re-runs each launch until the operator"
                + " resolves those bindings (Keys dialog) or any other save rewrites the file.",
                System.Diagnostics.TraceLevel.Error);
        }

        return fixedCount > 0 && verdict.CustomisedIds.Count == 0;
    }

    public KeyDefType? GetDefaultKey(CommandValues cmdId)
    {
        foreach (var def in _defaultKeys)
        {
            if (def.Id == cmdId) return def;
        }
        return null;
    }

    private static bool ExplicitlyUnbound(KeyDefType def) =>
        def.Key == Keys.None && def.SavedDefaultKey != Keys.None && _movedDefaults.ContainsKey(def.Id);

    /// <summary>
    /// Merge new defaults: find any command from _keydefDictionary that
    /// isn't yet in KeyDictionary and add it (with its default key).
    /// </summary>
    private void MergeNewDefaults(KeyDefType[]? saved = null)
    {
        // Build checkDict from KeyDictionary.
        var checkDict = new Dictionary<CommandValues, KeyTableEntry>();
        foreach (var entries in KeyDictionary.Values)
        {
            foreach (var item in entries)
            {
                if (!checkDict.ContainsKey(item.KeyDef.Id))
                    checkDict.Add(item.KeyDef.Id, item);
            }
        }

        bool needWrite = false;
        foreach (var item in _keydefDictionary.Values)
        {
            if (checkDict.ContainsKey(item.KeyDef.Id)) continue;

            // SetValues leaves an empty row empty when its built-in key is
            // held (#1430, repair round 2). SmartMergeDefaults may since have
            // cleared that holder as a stale binding, precisely so this
            // command can take its key over; give it the key now that it is
            // free, so the key is never left running nothing.
            if (item.KeyDef.Key == Keys.None)
            {
                if (saved?.Any(row => row.Id == item.KeyDef.Id && ExplicitlyUnbound(row)) == true) continue;
                var builtIn = GetDefaultKey(item.KeyDef.Id);
                if (builtIn != null && builtIn.Key != Keys.None
                    && HolderBeside(builtIn.Key, item.Scope, item.KeyDef.Id, Array.Empty<KeyDefType>()) == null)
                {
                    item.KeyDef.Key = builtIn.Key;
                    _context.Trace("KeyCommands: " + item.KeyDef.Id + " takes its built-in key "
                        + builtIn.Key + ", free again.");
                }
            }

            // Only a command that actually gains a key changes the map. An
            // unbound command is never in KeyDictionary, so before #1430's
            // repair round every unbound command read as "new" and every load
            // of every saved map rewrote the file, needed or not.
            if (AddToKeyDictionary(item))
            {
                needWrite = true;
                _context.Trace("KeyCommands:merged new item:" + item.KeyDef.Id + " " + item.KeyDef.Key);
            }
        }

        if (needWrite)
            Write();
    }

    /// <summary>The defaults version 6 moved, as they were before it (#362).</summary>
    private static readonly Dictionary<CommandValues, Keys> _movedDefaults = new()
    {
        [CommandValues.ModeUSB] = Keys.U | Keys.Alt,
        [CommandValues.ModeLSB] = Keys.L | Keys.Alt,
        [CommandValues.ModeCW] = Keys.C | Keys.Alt,
        [CommandValues.ModeAM] = Keys.A | Keys.Alt,
        [CommandValues.ModeFM] = Keys.F | Keys.Alt,
        [CommandValues.ModeDIGU] = Keys.D | Keys.Alt,
        [CommandValues.ModeDIGL] = Keys.D | Keys.Alt | Keys.Shift,
        [CommandValues.ToggleLoggingMode] = Keys.L | Keys.Control | Keys.Shift,
    };

    /// <summary>
    /// A file from before version 6 may not say what the default was when it was
    /// written. A key still on the default version 6 moved is then on the old
    /// default, not the operator's own choice, and moves with it.
    /// </summary>
    private static void RecordOldDefaults(KeyDefType[] savedItems)
    {
        foreach (var saved in savedItems)
        {
            if (saved.SavedDefaultKey == Keys.None
                && _movedDefaults.TryGetValue(saved.Id, out var old) && saved.Key == old)
                saved.SavedDefaultKey = old;
        }
    }

    /// <summary>
    /// Smart-merge changed defaults: for each command in the saved config,
    /// compare the savedDefaultKey to the current default. If the default changed
    /// and the user never customized (their key == old default), apply the new default.
    /// If they customized (their key != old default), keep their binding.
    /// </summary>
    private void SmartMergeDefaults(KeyDefType[] savedItems)
    {
        if (savedItems == null) return;
        bool needWrite = false;

        foreach (var saved in savedItems)
        {
            var currentDefault = GetDefaultKey(saved.Id);

            // Default-was-removed case: a command that used to have a default
            // key binding no longer does. If another command now claims this
            // key as its default — i.e., the key was reassigned in the
            // defaults table — clear the stale user binding so the new owner
            // can take over via MergeNewDefaults. Preserve the binding only
            // if the user explicitly customised it to a non-default key
            // (detected via SavedDefaultKey tracking when available).
            //
            // The "key is taken over" detection is the primary signal —
            // SavedDefaultKey-match is only used as a secondary check to
            // preserve verified customisations. XMLs written by older
            // versions (or by intermediate builds that didn't track
            // SavedDefaultKey cleanly) store SavedDefaultKey as Keys.None,
            // which made the original `saved.Key == saved.SavedDefaultKey`
            // strict check miss these cases. This revised logic treats an
            // untracked SavedDefaultKey as "assume user was on old default"
            // because a coincidental customisation that exactly matches a
            // new command's default is much less likely than a stale-binding
            // migration scenario.
            //
            // Concrete case driving this: Sprint 28 moved Shift+M from
            // MuteSlice (single-slice mute) to MuteAllSlices (multi-slice
            // mute). Users who had never customised Shift+M should get the
            // new behaviour automatically on first launch after the upgrade.
            //
            // 2026-08-07 extension (Tracks G and H, same gate independently):
            // the takeover check also runs when the command still EXISTS but
            // its current default is unbound (Keys.None) and its saved-default
            // history is untracked. Track G's case — SmeterDBM (default None
            // since Jim's original) sat on Ctrl+Shift+W and silently shadowed
            // the Global OpenAudioWorkshop chord via Lookup's scoped-wins
            // rule, because the old `currentDefault == null` gate never fired
            // for a still-present command. Track H's case — MemoryScan's
            // Ctrl+Shift+M and SpeakFrequency's Ctrl+Shift+F moved to the
            // promoted meta-commands (ToggleTuningMode / ToggleFreqReadout);
            // untracked files would compare None == None, keep the stale
            // binding, and shadow the new owner's default. Commands whose
            // default CHANGED from a real key to None keep the normal
            // default-changed path below (SavedDefaultKey is non-None there,
            // with the same outcome: stale never-customized bindings clear,
            // explicit customizations stay).
            if (currentDefault == null ||
                (currentDefault.Key == Keys.None && saved.SavedDefaultKey == Keys.None))
            {
                if (saved.Key != Keys.None)
                {
                    bool keyTakenByAnotherDefault = false;
                    foreach (var otherDef in _defaultKeys)
                    {
                        // Only a key two commands cannot share: Alt+D is the log's
                        // date key and an operator may still have digital USB on it.
                        if (otherDef.Id != saved.Id && otherDef.Key == saved.Key
                            && ScopesCollide(otherDef.Scope, currentDefault?.Scope ?? KeyScope.Global))
                        {
                            keyTakenByAnotherDefault = true;
                            break;
                        }
                    }

                    // If SavedDefaultKey IS tracked (non-None) and doesn't
                    // match the user's current key, the user explicitly
                    // customised — preserve their binding. Otherwise we
                    // treat them as being on the old default and migrate.
                    bool userExplicitlyCustomised =
                        saved.SavedDefaultKey != Keys.None && saved.Key != saved.SavedDefaultKey;

                    if (keyTakenByAnotherDefault && !userExplicitlyCustomised)
                    {
                        _context.Trace($"KeyCommands:SmartMerge: {saved.Id} default removed and key {saved.Key} taken over by another command's default, clearing user's stale binding (SavedDefaultKey={saved.SavedDefaultKey})");
                        if (KeyDictionary.TryGetValue(saved.Key, out var staleEntries))
                        {
                            staleEntries.RemoveAll(e => e.KeyDef.Id == saved.Id);
                            if (staleEntries.Count == 0) KeyDictionary.Remove(saved.Key);
                        }
                        var staleKt = Lookup(saved.Id);
                        if (staleKt != null) staleKt.KeyDef.Key = Keys.None;
                        needWrite = true;
                    }
                }
                continue;
            }

            // If saved default matches current default, nothing changed.
            if (saved.SavedDefaultKey == currentDefault.Key) continue;

            // Default changed. Did the user customize this key?
            if (saved.Key == saved.SavedDefaultKey)
            {
                // User never customized — they had the old default. Apply new default.
                _context.Trace($"KeyCommands:SmartMerge: {saved.Id} default changed {saved.SavedDefaultKey} -> {currentDefault.Key}, updating");

                // Remove old key binding from KeyDictionary.
                if (saved.Key != Keys.None && KeyDictionary.TryGetValue(saved.Key, out var oldEntries))
                {
                    oldEntries.RemoveAll(e => e.KeyDef.Id == saved.Id);
                    if (oldEntries.Count == 0) KeyDictionary.Remove(saved.Key);
                }

                // Update the KeyTableEntry and re-add to dictionary.
                var kt = Lookup(saved.Id);
                if (kt != null)
                {
                    // The operator put another command on the new key: theirs keeps
                    // it, and this one has no key until they give it one.
                    bool operatorHasIt = currentDefault.Key != Keys.None
                        && FindBindingConflicts(currentDefault.Key, saved.Id)
                            .Any(c => GetDefaultKey(c.Id)?.Key != currentDefault.Key);
                    if (operatorHasIt)
                    {
                        _context.Trace($"KeyCommands:SmartMerge: {currentDefault.Key} is the operator's own key for another command, so {saved.Id} has none");
                        kt.KeyDef.Key = Keys.None;
                        needWrite = true;
                        continue;
                    }
                    kt.KeyDef.Key = currentDefault.Key;
                    kt.KeyDef.Scope = currentDefault.Scope;
                    if (currentDefault.Key != Keys.None)
                        AddToKeyDictionary(kt);
                }

                needWrite = true;
            }
            else
            {
                // User customized this key — keep their binding.
                _context.Trace($"KeyCommands:SmartMerge: {saved.Id} default changed but user has custom key {saved.Key}, keeping");
            }
        }

        if (needWrite)
            Write();
    }

    // ────────────────────────────────────────────────────────────────
    //  Keys surface editor API — QB Track H (2026-08-07)
    //  Live rebinding against the same KeyDictionary the dispatcher reads,
    //  persisted through the existing Write() path (KeyDefs.xml). The Keys
    //  dialog is the only intended caller.
    // ────────────────────────────────────────────────────────────────

    /// <summary>A binding that would collide with a proposed key.</summary>
    public sealed class BindingConflict
    {
        public CommandValues Id { get; init; }
        public string Description { get; init; } = "";
        public KeyScope Scope { get; init; }
        /// <summary>False for CW message keys — those are managed by the CW
        /// Messages editor and can't be stolen from here.</summary>
        public bool CanSteal { get; init; }
    }

    /// <summary>
    /// True when two scopes can be active at the same time, i.e. a shared
    /// key would be ambiguous. Mirrors ValidateKeyBindings and the runtime
    /// ScopeMatchesMode logic: Global collides with everything; Radio never
    /// collides with Logging.
    /// </summary>
    public static bool ScopesCollide(KeyScope a, KeyScope b)
    {
        if (a == b) return true;
        return a == KeyScope.Global || b == KeyScope.Global;
    }

    /// <summary>
    /// Find every existing binding that collides with putting
    /// <paramref name="key"/> on <paramref name="forCommand"/>.
    /// </summary>
    public List<BindingConflict> FindBindingConflicts(Keys key, CommandValues forCommand)
    {
        var result = new List<BindingConflict>();
        if (key == Keys.None) return result;
        var target = Lookup(forCommand);
        var targetScope = target?.Scope ?? KeyScope.Global;
        if (!KeyDictionary.TryGetValue(key, out var entries)) return result;
        foreach (var e in entries)
        {
            if (e.KeyDef.Id == forCommand) continue;
            if (!ScopesCollide(targetScope, e.Scope)) continue;
            result.Add(new BindingConflict
            {
                Id = e.KeyDef.Id,
                Description = e.KeyType == KeyTypes.CWText
                    ? "Message: " + e.HelpText
                    : e.HelpText,
                Scope = e.Scope,
                CanSteal = e.KeyType != KeyTypes.CWText,
            });
        }
        return result;
    }

    /// <summary>
    /// Apply a new key to a command — the live-rebind core. Removes the
    /// command's old binding, optionally unbinds colliding commands
    /// (steal), installs the new key into the dispatch dictionary, and
    /// persists. Keys.None unbinds. Returns false if a non-stealable
    /// conflict remains or the command is unknown; no changes are made in
    /// that case.
    /// </summary>
    public bool ApplyBinding(CommandValues id, Keys newKey, bool stealConflicts)
    {
        var entry = Lookup(id);
        if (entry == null) return false;

        var conflicts = FindBindingConflicts(newKey, id);
        if (conflicts.Count > 0 && (!stealConflicts || conflicts.Any(c => !c.CanSteal)))
            return false;

        // Steal: unbind each colliding command.
        foreach (var c in conflicts)
        {
            var victim = Lookup(c.Id);
            if (victim == null) continue;
            RemoveFromKeyDictionary(victim);
            victim.KeyDef.Key = Keys.None;
        }

        // Move this command onto the new key.
        RemoveFromKeyDictionary(entry);
        entry.KeyDef.Key = newKey;
        if (newKey != Keys.None)
            AddToKeyDictionary(entry);

        Write();
        _context.Trace($"KeyCommands:ApplyBinding {id} -> {newKey} (steal={stealConflicts})");
        return true;
    }

    /// <summary>
    /// Reset one command to its built-in default key. Same conflict
    /// semantics as ApplyBinding. Commands with no default entry unbind.
    /// </summary>
    public bool ResetBindingToDefault(CommandValues id, bool stealConflicts, out Keys defaultKey)
    {
        defaultKey = GetDefaultKey(id)?.Key ?? Keys.None;
        return ApplyBinding(id, defaultKey, stealConflicts);
    }

    /// <summary>
    /// Reset every binding to the defaults table and persist. CW message
    /// keys are re-installed afterwards (SetValues clears them).
    /// </summary>
    public void ResetAllBindingsToDefault()
    {
        KeyTableToDefault(true);
        UpdateCWText();
        _context.Trace("KeyCommands:ResetAllBindingsToDefault");
    }

    /// <summary>Remove a command's current key from the dispatch dictionary.</summary>
    private void RemoveFromKeyDictionary(KeyTableEntry entry)
    {
        var oldKey = entry.KeyDef.Key;
        if (oldKey == Keys.None) return;
        if (KeyDictionary.TryGetValue(oldKey, out var list))
        {
            list.RemoveAll(e => e.KeyDef.Id == entry.KeyDef.Id);
            if (list.Count == 0) KeyDictionary.Remove(oldKey);
        }
    }

    // ────────────────────────────────────────────────────────────────
    //  Static helpers
    // ────────────────────────────────────────────────────────────────

    private static readonly string[] NameTable = Enum.GetNames(typeof(CommandValues));
    private static readonly int[] IdTable = (int[])Enum.GetValues(typeof(CommandValues));

    /// <summary>
    /// Get the command id from the type name.
    /// </summary>
    public static CommandValues GetKeyFromTypename(string name)
    {
        for (int i = 0; i < NameTable.Length; i++)
        {
            if (NameTable[i] == name)
                return (CommandValues)IdTable[i];
        }
        return CommandValues.NotACommand;
    }

    // ────────────────────────────────────────────────────────────────
    //  Main dispatch
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Perform the command for this key.
    /// </summary>
    /// <returns>true if we handled the command</returns>
    public bool DoCommand(Keys k) => DoCommand(k, fromDialog: false);

    /// <summary>Carry the event's repeat bit through the chord-only registry, including the log form's table.</summary>
    public bool WithKeyRepeat(bool isRepeat, Func<bool> dispatch) =>
        _context.GetMainWindow()?.WithKeyRepeat(isRepeat, dispatch) ?? dispatch();

    /// <summary>
    /// The dispatch core. <paramref name="fromDialog"/> is true when the call
    /// arrived through the WPF dialog routing (preview/bubble class handlers)
    /// rather than the main window's ProcessCmdKey — the value sub-layer's
    /// confirm-and-pass-through needs to know, because a key released from
    /// the layer must reach the DIALOG pipeline there (scope discipline) and
    /// be re-dispatched here on the main path.
    /// </summary>
    internal bool DoCommand(Keys k, bool fromDialog) => NamingThePress(k, () => Dispatch(k, fromDialog));

    /// <summary>
    /// Run a key with its name said in front of what it does, at Chatty (#778,
    /// <see cref="Radios.Speech.PressedKeyName"/>). Every key that reaches this
    /// table or a live layer comes through here. A key nothing here took is not
    /// named: whatever has the focus answers it.
    /// </summary>
    private bool NamingThePress(Keys k, Func<bool> run)
    {
        if ((k & Keys.KeyCode) is Keys.None or Keys.Menu or Keys.ControlKey or Keys.ShiftKey) return run();
        // "JJ" and a layer's own name are said at every level and are not key
        // names (Noel, 2026-10-21), so those presses add nothing in front.
        bool saysItsOwnName = k == (Keys.J | Keys.Control)
            || ((_leaderKeyActive || _leaderHelpArmed) && KeyInventory.OpensALayer(k));
        Radios.Speech.PressedKeyName.Press(saysItsOwnName ? null : KeyManifest.FormatKey(k));
        bool took = run();
        if (!took) Radios.Speech.PressedKeyName.NotAPress();
        return took;
    }

    private bool Dispatch(Keys k, bool fromDialog)
    {
        _context.Trace("DoCommand:" + ((int)k).ToString("x8"));
        bool rv = false;

        // Just return if this is just the shift, alt, or control key.
        int theKey = (int)(k & Keys.KeyCode);
        if (theKey == (int)Keys.Menu || theKey == (int)Keys.ControlKey ||
            theKey == (int)Keys.ShiftKey || theKey == 0)
            return rv;

        // A layer opened in a dialog that has since closed: this key is on
        // Home, which is not the layer's window, so it goes on as a Home key.
        if (!fromDialog) LetGoOfLayerOutsideItsWindow(null, windowIsHelpSurface: false, "a key on Home");

        // === VALUE SUB-LAYER DISPATCH (#305 pattern — the audio and filter
        // layers today) ===
        // Ahead of the one-shot leader: the layer stays live across keys.
        // The engine decides; this block only routes.
        if (_valueLayer != null)
        {
            switch (DoValueLayerKey(k))
            {
                case Radios.ValueLayerKeyResult.PassThrough:
                    if (LayerBinding(k, CommandValues.TuneToggle)) return false;
                    // Alt+F4, and a key that acts in place and that THIS table
                    // can run (InPlaceVerdictFor): the verbosity cycle. They
                    // fall through to the rest of this dispatch with the
                    // layer still live.
                    //
                    // An in-place key with NO row in this table never comes
                    // back here: push to talk and the transmit lock. The engine
                    // refuses it (LayerKeyUnavailableHere), consumes it and
                    // keeps the layer open. A layer is only asked about one
                    // when nothing would act on it: on Home, with its own
                    // gates met, MainWindow_PreviewKeyDown acts on both before
                    // it asks a layer anything, and in a WPF dialog
                    // DialogTransmitKeys takes them in the Window class handler
                    // (#778c), except Shift+Space over an editable text box,
                    // which the door leaves to the text box and the layer then
                    // refuses. What is left is the WinForms log form, and Home
                    // with focus outside the fields or the radio off.
                    break;

                case Radios.ValueLayerKeyResult.ClosedPassThrough:
                    // Not returned by the engine from #778b (the only ways
                    // out of a layer are Enter, Escape and the JJ key) until
                    // 2026-12-20; now only for a key a layer names in
                    // ConfirmThenActKeys, which is the tuning layer's Ctrl+F
                    // (Noel 2026-12-20 21:53): the box opens here, after the
                    // layer has closed, never over it.
                    //
                    // The box is opened DIRECTLY, as the JJ key's Ctrl+F opens
                    // it, and not by sending the key on through the registry
                    // (repair 3). The registry route worked only on Home: in
                    // a WPF dialog the key went back to the dialog, whose
                    // bubble path runs Global rows only, and SetFreq is Radio;
                    // in Logging mode the Radio row is filtered out; and the
                    // log entry window's own table has no SetFreq row at all.
                    // In all three the layer closed and nothing opened. This
                    // opens the one box and nothing else, so Radio-scope
                    // dispatch from dialogs is not widened. The box takes the
                    // active window, the host the layer was in, as its owner,
                    // as the JJ key's route does.
                    if (IsFrequencyBoxChord(k))
                    {
                        _context.Trace("Layer: " + k + " confirmed the layer, opening the frequency box" + (fromDialog ? " from a dialog" : ""));
                        OpenFrequencyBox();
                        return true;
                    }
                    // Any other confirm-then-act key: it now means what it
                    // always means. From a dialog, returning false lets the
                    // dialog and then the bubble handler take it (Global
                    // scope discipline intact). On the main path, re-dispatch
                    // so a registry chord fires exactly as if the layer had
                    // already been closed.
                    return fromDialog ? false : Dispatch(k, fromDialog);

                default:
                    return true; // consumed — handled, closed, or handed off
            }
        }

        // === LEADER KEY DISPATCH ===
        if (_leaderKeyActive)
        {
            _leaderKeyActive = false;
            if (k == Keys.Escape)
            {
                LeaderCancel();
                return true;
            }
            return DoLeaderCommand(k);
        }

        // === LEADER HELP-ARMED DISPATCH (#303) ===
        // Reached only after the unknown-key answer, which is the answer that
        // TELLS the operator H and Escape are still live: at Chatty the
        // sentence that names them, below Chatty the invalid tone that the
        // sentence taught them (#528). The layer is never silently sticky: it
        // stays armed exactly when it has just said so, and for nothing but
        // the keys it named. The arming is the same at every verbosity —
        // verbosity changes what is said, never what happens.
        if (_leaderHelpArmed)
        {
            _leaderHelpArmed = false;
            if (k == Keys.Escape)
            {
                LeaderCancel();
                return true;
            }
            if (IsNearMissChord(k))
            {
                // #693: the chord the near miss just named. The operator
                // pressed it, so it runs exactly as Ctrl+J then that chord.
                _leaderNearMissChord = Keys.None;
                _leaderNearMissSecondChord = Keys.None;
                return DoLeaderCommand(k);
            }
            if (IsLeaderHelpKey(k))
            {
                // H lists, the slash key explores — the same two doors the
                // switch offers, so the armed layer cannot answer a key
                // differently from the open one.
                if (k == Keys.H) LeaderKeyHelp(); else OpenKeyExplorer();
                return true;
            }
            // Anything else: the layer has let go, and this key is NOT
            // consumed. It goes on to do exactly what it would have done had
            // the layer never lingered — which is what "exits exactly as
            // today" has to mean, or a keystroke the operator meant for the
            // field would vanish into a mode they did not ask for.
        }

        // Check for leader key trigger (Ctrl+J).
        if (k == (Keys.J | Keys.Control))
        {
            _leaderKeyActive = true;
            EarconPlayer.LeaderEnterTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("leader.armed"), Radios.VerbosityLevel.Terse, true);
            return true;
        }

        // Look in KeyDictionary.
        var kt = Lookup(k);
        if (kt != null)
        {
            // #703 J4 (Noel, 2026-11-09 20:40): the four tuning chords give the
            // arrows back where they change the focused thing's own value
            // (a Home value or cycle field, a list, a grid, a tree, a combo
            // box, a text box). Asked HERE, before the no-radio guard and
            // before the key is marked handled, because a handler cannot
            // yield: by the time it runs the key is consumed. Not handled, so
            // the key goes on to the focused control.
            // Only on the arrow chords themselves (#703 repair one): a tuning
            // command on a key of the operator's own still runs here.
            if (TuningChordYield.Yields(kt.KeyDef.Id, k, TuningFocusProbe))
            {
                _context.Trace("DoCommand: " + kt.KeyDef.Id + " left to the focused control");
                return false;
            }

            // Radio-scope commands need a connected radio.
            // Without one, announce "no radio connected" instead of letting
            // the handler go silent (or worse, open a dialog with no radio,
            // which was the C.4d test failure 2026-04-28). Global scope works
            // without a radio by definition; Logging scope has its own guard.
            // Mirrors ApplicationEvents.vb ExecuteCommandCallback guard for
            // the Command Finder / menu path. This DoCommand path covers
            // direct keystrokes — the actual user-facing dispatch.
            //
            // RunsWithoutRadio opt-out: a small locked list of commands
            // (SetFreq, ShowMemory) work meaningfully with no radio — easter
            // eggs, calibration-ref entry, just-typing-a-frequency-to-remember.
            // For those, fall through to the handler; it owns the no-radio
            // behavior including any necessary speech.
            if (_context.GetRigControl() == null &&
                !kt.RunsWithoutRadio &&
                kt.Scope == Radios.KeyScope.Radio)
            {
                Radios.ScreenReaderOutput.SpeakNoRadioConnected(kt.ShortActionLabel);
                return true; // consumed — don't leak to other handlers
            }

            CommandId = kt.KeyDef.Id;
            _context.Trace("DoCommand:" + CommandId);
            // Mark handled BEFORE calling the routine — even if it throws,
            // we still consumed the key so it doesn't leak to the MenuStrip.
            rv = true;
            try
            {
                kt.Handler?.Invoke();
            }
            catch (Exception ex)
            {
                // Every handler's exception is traced with its message (#1364).
                // This used to trace "no rig setup" and drop the message
                // whenever the radio-power flag read false, which it did from
                // February on, so every exception in every key handler since
                // then reached the trace as "no rig setup".
                _context.Trace("DoCommand:" + CommandId + " threw " + ex.GetType().Name + ": " + ex.Message
                    + (_context.GetRigControl() == null ? " (no radio)" : ""));
            }
        }
        else
        {
            // If the key looks like a message hotkey — Ctrl plus a digit,
            // which is where the message slots live by convention and by the
            // F5-F11 migration — say why nothing happened. Ctrl+0 through
            // Ctrl+9 (Sprint 48 Track A, #151): the library has no slot cap,
            // and ten digits is the whole chord space, so the hint covers all
            // of it rather than the seven the migration happened to fill.
            var keyCode = k & Keys.KeyCode;
            var mods = k & Keys.Modifiers;
            if (mods == Keys.Control && keyCode >= Keys.D0 && keyCode <= Keys.D9)
            {
                var cwText = _context.GetCWText();
                string line = cwText.Length == 0
                    ? Radios.Lexicon.Get("settings.cw.no_messages_configured")
                    : Radios.Lexicon.Get("settings.cw.no_message_on_key", ("key", KeyManifest.FormatKey(k)));
                Radios.ScreenReaderOutput.Speak(line, Radios.Speech.SpeechIntent.Interrupt,
                    Radios.VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.MessageKey);
                rv = true;
            }
            else
            {
                _context.Trace("DoCommand:key not found:" + k);
            }
        }

        return rv;
    }

    // ────────────────────────────────────────────────────────────────
    //  Global routing for WPF dialog windows — Audio Arc Keys Track
    //  (2026-08-11).
    //
    //  THE DEFECT: KeyScope.Global was only global inside the main window.
    //  The main content is a UserControl in an ElementHost, so every key it
    //  sees flows through ShellForm.ProcessCmdKey → DoCommand before WPF —
    //  Global commands work anywhere there. But dialogs are separate WPF
    //  Windows with their own input path: no ProcessCmdKey, no DoCommand,
    //  nothing. Every Global chord died inside every dialog, and worse,
    //  WPF access-key matching could STEAL a dead chord — Alt+Shift+S
    //  (Speak Transmit Status) fired Save Audio Preset inside the Audio
    //  Workshop via the Save button's S mnemonic. Field-confirmed by Noel
    //  2026-08-11, in the one dialog where he most needed the TX status.
    //
    //  THE FIX: class handlers on typeof(Window), registered once, so every
    //  WPF dialog — present and future — routes through the same registry:
    //
    //  - The BUBBLING KeyDown handler dispatches Global-scope registry
    //    bindings, the Ctrl+J leader trigger, and (while armed) leader /
    //    volume-mode follow-on keys. Bubbling is the deliberate choice:
    //    it runs AFTER every dialog-local Preview and control handler
    //    (dialog-owned keys like the Workshop's two-stage Escape, Ctrl+S
    //    Save, and plain typing all win), but BEFORE AccessKeyManager's
    //    mnemonic matching in PostProcessInput — marking the event handled
    //    is what stops the mnemonic steal.
    //  - The PREVIEW handler is inert until a leader or volume mode is
    //    ARMED; then it feeds every key to DoCommand ahead of the dialog —
    //    main-window parity (ProcessCmdKey does the same there), so
    //    volume-mode arrows are not eaten by a focused TextBox and Escape
    //    cancels the mode rather than closing the dialog. PTT safety
    //    carve-out: while the radio is transmitting, Escape belongs to
    //    unkey (Track A's rule stands) — the armed mode is dropped
    //    silently and the key travels on.
    //
    //  Scope discipline: ONLY Global-scope entries dispatch from dialogs.
    //  Radio/Classic/Modern/Logging chords stay inert so dialog-local keys
    //  (e.g. Ctrl+S in the Workshop) are never stolen. CW message keys are
    //  excluded too: their Scope is Global only by constructor default, the
    //  inventory documents them as Radio, and firing CW on the air from a
    //  dialog keystroke would be a surprise, not a fix.
    //
    //  Residual gap, documented honestly: legacy WinForms-hosted surfaces
    //  (e.g. the Flex filter forms, WebView2 auth) are not WPF Windows and
    //  are NOT covered by these handlers.
    // ────────────────────────────────────────────────────────────────

    private static KeyCommands? _globalRoutingOwner;
    private static bool _globalRoutingInstalled;

    /// <summary>
    /// Register the class handlers exactly once, owned by the first (main)
    /// KeyCommands instance. LogEntry's myKeyCommands subclass uses the
    /// two-arg constructor and never installs.
    /// </summary>
    private void InstallGlobalWindowRouting()
    {
        if (_globalRoutingInstalled) return;
        _globalRoutingInstalled = true;
        _globalRoutingOwner = this;
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Window),
            System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            new System.Windows.Input.KeyEventHandler(AnyWindowPreviewKeyDown));
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Window),
            System.Windows.Input.Keyboard.KeyDownEvent,
            new System.Windows.Input.KeyEventHandler(AnyWindowKeyDown));
        // #778c: the release half of push to talk from a dialog. The down
        // half rides AnyWindowPreviewKeyDown; the up must be its own class
        // handler because a key-up is never a command and the preview
        // key-down route never sees one. Without it a hold keyed in a dialog
        // could only end by the window closing or losing focus.
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Window),
            System.Windows.Input.Keyboard.PreviewKeyUpEvent,
            new System.Windows.Input.KeyEventHandler(AnyWindowPreviewKeyUp));
        // #846: a JJ Flexible dialog taking the keyboard closes a layer left
        // open underneath it. handledEventsToo, because whether a control marked
        // the focus change handled says nothing about where focus went.
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Window),
            System.Windows.Input.Keyboard.GotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler(AnyWindowGotKeyboardFocus),
            handledEventsToo: true);
        _context.Trace("KeyCommands: global window routing installed");
    }

    /// <summary>
    /// The keyboard landed in a WPF window of ours. Home never comes here: it
    /// sits in the shell, not in a WPF window.
    /// </summary>
    private static void AnyWindowGotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        _globalRoutingOwner?.LetGoOfLayerOutsideItsWindow(sender, IsHelpSurfaceWindow(sender), "focus went to " + sender);
    }

    private static bool IsHelpSurfaceWindow(object window) =>
        KeyHelpSurfaces.IsOpen || (window is System.Windows.Window w && KeyHelpSurfaces.IsSurface(w));

    /// <summary>
    /// A value layer belongs to the window it opened in. A JJ Flexible dialog
    /// taking the keyboard closes it KEEPING its changes (#846), so nothing on
    /// the radio moves because a dialog opened, and the keys in that dialog are
    /// the dialog's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What this ends.</b> JJ key, N, B left the noise layer open on Home,
    /// the operator's own Radio, Disconnect opened a question over it, and
    /// every Tab in the question spoke the layer's refusal. The first Escape
    /// went to the layer as a cancel, which switched the noise blanker back on
    /// behind a dialog about saving the station.
    /// </para>
    /// <para>
    /// <b>The window it opened in, not Home alone, on purpose.</b> "The mic
    /// check works from inside the Audio Workshop" is a promise this class and
    /// <see cref="KeyHelpSurfaces"/> both state: a layer opened IN a dialog
    /// rides values there, and #778's rulings on Tab, push to talk and Escape
    /// are written for that case. What this rules out is a layer outliving the
    /// window it was opened in, in either direction.
    /// </para>
    /// <para>
    /// <b>A help surface is the exception.</b> H opens the layer's own key
    /// list from inside the layer, and the layer is still there when it closes.
    /// </para>
    /// <para>
    /// <b>No sentence, only the layer's closing tone.</b> A screen reader
    /// flushes its speech when the focused window changes, so a sentence said
    /// here would be cut by the very window that caused it. A tone is not. A
    /// program that is not ours is not this path: that is #750's timeout.
    /// </para>
    /// <para>
    /// <b>Not covered:</b> the older dialogs, a WinForms form or a native task
    /// dialog over Home. Those raise no WPF focus event and their keys never
    /// reach this class, so the layer takes nothing from them, but it is still
    /// open when the operator comes back.
    /// </para>
    /// <para>
    /// <b>A layer with no window is Home's.</b> One opened from another program
    /// has a little window of its own (#749) and is stamped with it before that
    /// window is shown, so the same rule covers it.
    /// </para>
    /// </remarks>
    /// <param name="window">The window holding the keyboard, null for Home.</param>
    /// <param name="windowIsHelpSurface">True for a key help surface.</param>
    /// <param name="why">For the trace.</param>
    /// <returns>True when a layer closed.</returns>
    internal bool LetGoOfLayerOutsideItsWindow(object? window, bool windowIsHelpSurface, string why)
    {
        var layer = _valueLayer;
        if (layer == null || windowIsHelpSurface || ReferenceEquals(window, _liveLayerWindow)) return false;
        _context.Trace("ValueLayer:closed keeping its changes (" + why + ")");
        _valueLayer = null;
        layer.CloseForAnotherWindow();
        return true;
    }

    /// <summary>
    /// Is a value sub-layer live on the owning (main) instance? For the main
    /// window's Tab gate (#778c): Tab is refused while a layer is live and is
    /// left to WPF otherwise, and the main window has no instance of its own
    /// to ask. False where no routing owner exists (tests, the log form).
    /// </summary>
    internal static bool AValueLayerIsLive => _globalRoutingOwner?._valueLayer != null;

    /// <summary>
    /// Home's step 2 asks this before it moves the filter on a bracket key:
    /// with a layer live the bracket is the layer's, whether it binds it or
    /// refuses it (Noel, 2026-10-21 06:37), and the main window does nothing
    /// more with it. False where no routing owner exists or no layer is live.
    /// </summary>
    internal static bool LiveLayerTakesKeyFirst(Keys k) =>
        _globalRoutingOwner?.OfferKeyToLiveLayerFirst(k) == true;

    /// <summary>
    /// A key the main window would act on before it asks a layer anything,
    /// given to the live layer instead. Routed as
    /// <see cref="DoCommand(Keys, bool)"/> routes a key on Home: a layer that
    /// belongs to a dialog's window is let go first. True when the layer took
    /// the key, which includes refusing it.
    /// </summary>
    internal bool OfferKeyToLiveLayerFirst(Keys k)
    {
        LetGoOfLayerOutsideItsWindow(null, windowIsHelpSurface: false, "a key on Home");
        if (_valueLayer == null || _context.GetRigControl() == null) return false;
        return NamingThePress(k, () => DoValueLayerKey(k) != Radios.ValueLayerKeyResult.PassThrough);
    }

    /// <summary>
    /// Windows asked for the menu bar from the keyboard (Alt or F10 on its own)
    /// and a layer is open on Home: the layer refuses it, as it refuses every
    /// Alt chord, and the bar stays shut (Noel, 2026-10-21 20:50). False with no
    /// layer live, so the bar opens as always.
    /// </summary>
    public static bool ALiveLayerRefusesTheMenuBar()
    {
        var owner = _globalRoutingOwner;
        if (owner == null) return false;
        owner.LetGoOfLayerOutsideItsWindow(null, windowIsHelpSurface: false, "the menu bar on Home");
        if (owner._valueLayer == null) return false;
        owner._valueLayer.RefuseMenuBar();
        return true;
    }

    /// <summary>
    /// Preview key-UP in any WPF window: a Space release is a push-to-talk
    /// release through the dialog door (#778c), the same edge Home's
    /// PreviewKeyUp uses. Marked handled only when it unkeyed a hold, so a
    /// Space that pressed a button still completes its click on the way up.
    /// </summary>
    private static void AnyWindowPreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Handled) return;
        // A real hold's release goes first. Any other Space up may belong to one
        // the bridge held back (#749), which nothing here ever saw go down.
        if (IsSpace(e) && DialogTransmitKeys.HoldInFlight?.Invoke() != true
            && SystemWideKeys.RetainedSpaceAfterHookLoss(down: false))
        {
            e.Handled = true;
            return;
        }
        if (DialogTransmitKeys.OnPreviewKeyUp(e)) e.Handled = true;
    }

    /// <summary>
    /// Preview (tunnel) phase. Two jobs, in this order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>First, always: the transmit keys (#778c).</b> Ctrl+Space and
    /// Shift+Space in any WPF window are push to talk and the transmit lock,
    /// exactly as on Home, a layer or leader live or not (Noel, 2026-10-21
    /// 06:30: they "should never be used to activate a button in a dialog").
    /// <see cref="DialogTransmitKeys"/> decides and hands the edge to the one
    /// pipeline; it runs ahead of the mode check below so a live layer no
    /// longer refuses push to talk from a dialog, and ahead of every control
    /// so a focused button is never pressed by it. The one exception is
    /// Shift+Space with an editable text control focused, which types a
    /// space (Noel 06:42), and which this door declines so the TextBox gets
    /// it as before.
    /// </para>
    /// <para>
    /// <b>Then, ONLY while a leader or a value layer is armed:</b> every key
    /// routes through DoCommand ahead of the dialog's own handling — exact
    /// parity with the main window, where ProcessCmdKey feeds an armed mode
    /// before any control sees the key. Without this, a focused TextBox or
    /// list would eat a layer's arrows at its own KeyDown, and a leader
    /// follow-on letter could both dispatch AND type into the field. The
    /// modes stay polite on their own: the value layer passes Alt chords and
    /// F1 through untouched, and bare modifier presses fall out of DoCommand
    /// unhandled.
    /// </para>
    /// </remarks>
    private static void AnyWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var kc = _globalRoutingOwner;
        if (kc == null || e.Handled) return;
        // A Space the bridge held back, in case the hook that eats its repeats
        // has gone (#749): never a press here, or it would key the radio.
        if (IsSpace(e) && SystemWideKeys.RetainedSpaceAfterHookLoss(down: true)) { e.Handled = true; return; }
        // The same routing for every window of ours; the layer window only has
        // to be told when a key is done with, because it may have been the last.
        if (kc.IsTheLayerWindow(sender))
        {
            if (kc.InTheLayerWindow(WpfKeyConverter.ToWinFormsKeys(e), () => PreviewKeyDownInAnyWindow(kc, sender, e))) e.Handled = true;
        }
        else PreviewKeyDownInAnyWindow(kc, sender, e);
    }

    private static bool IsSpace(System.Windows.Input.KeyEventArgs e) =>
        (e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key) == System.Windows.Input.Key.Space;

    /// <summary>
    /// Escape went to the transmitter: the JJ key and a live layer go with it.
    /// A forced drop KEEPS the value, never restores: a restore is a write, and
    /// mid-transmit is no time to write.
    /// </summary>
    private void DropArmedModes()
    {
        _leaderKeyActive = false;
        _leaderHelpArmed = false;
        if (_valueLayer != null) { _valueLayer.Drop(); _valueLayer = null; }
    }

    private static void PreviewKeyDownInAnyWindow(KeyCommands kc, object sender, System.Windows.Input.KeyEventArgs e)
    {
        // The focus event closes this first; a key is the backstop for a
        // window that got the keyboard without one. Ahead of everything, so
        // no key below sees a layer that is not this window's.
        kc.LetGoOfLayerOutsideItsWindow(sender, IsHelpSurfaceWindow(sender), "a key in " + sender);
        if (kc._valueLayer != null && kc.StopLayerTune(WpfKeyConverter.ToWinFormsKeys(e)))
        {
            e.Handled = true;
            return;
        }
        if (DialogTransmitKeys.OnPreviewKeyDown(sender, e))
        {
            // Escape that unkeyed (repair round one, B1) also drops an armed
            // mode, exactly as the Escape-while-transmitting block below does
            // when nothing unkeys: a forced drop KEEPS the value, never
            // restores, because mid-transmit is no time to write.
            var took = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (took == System.Windows.Input.Key.Escape) kc.DropArmedModes();
            e.Handled = true;
            return;
        }
        if (!kc._leaderKeyActive && kc._valueLayer == null)
        {
            // TWO live modes: the leader itself and a value sub-layer (#305 —
            // the audio and filter layers, and whatever follows them; volume
            // mode was the third until Sprint 44 Track I folded it into the
            // audio layer). Either falls through to be handled; only when
            // NEITHER is live do we reach the help-armed question below.
            // Sprint 37 merged Track C's value-layer condition with Track D's
            // help-armed block — each was correct alone and neither was
            // sufficient.
            //
            // Help-armed (#303) is a much thinner claim on the keyboard than a
            // fully armed leader: only the three keys that lead OUT of the
            // layer are ours. Everything else releases the state HERE and is
            // left completely alone — it never enters DoCommand, so a dialog's
            // own key cannot be re-routed through the main-window registry on
            // its way past a mode the operator did not ask for.
            if (!kc._leaderHelpArmed) return;
            var pressed = WpfKeyConverter.ToWinFormsKeys(e);
            if (pressed != Keys.Escape && !IsLeaderHelpKey(pressed) && !kc.IsNearMissChord(pressed))
            {
                kc._leaderHelpArmed = false;
                return;
            }
        }
        else if (KeyHelpSurfaces.IsOpen && !kc._leaderKeyActive)
        {
            // Sprint 44 Track K: a key help surface is open over a live layer.
            // The surface is asked first: its arrows move its rows and its
            // Escape closes IT. A layer's key list then sends the layer's own
            // keys on to the layer (LayerKeyList, #158, ruled 2026-12-27);
            // the explorer keeps them all. Only the one-shot leader still
            // tunnels, so Ctrl+J inside the surface works exactly as it does
            // in every other dialog.
            return;
        }
        var raw = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;

        // PTT safety wins over mode cancel: while transmitting, let Escape
        // travel to whoever unkeys (Audio Check two-stage Escape, transmit
        // lock). Drop the armed mode so it cannot fire later unexpectedly.
        if (raw == System.Windows.Input.Key.Escape)
        {
            var rig = kc._context.GetRigControl();
            if (rig != null && rig.Transmit)
            {
                kc.DropArmedModes();
                return;
            }
        }

        // Stash the keystroke's origin for handlers that need to know which
        // element the operator is on (Ctrl+F1) — see _dispatchOriginalSource.
        _dispatchOriginalSource = e.OriginalSource as System.Windows.DependencyObject;
        try
        {
            if (kc.WithKeyRepeat(e.IsRepeat, () => kc.DoCommand(WpfKeyConverter.ToWinFormsKeys(e), fromDialog: true)))
                e.Handled = true;
        }
        finally
        {
            _dispatchOriginalSource = null;
        }
    }

    /// <summary>
    /// Bubble phase: dispatch Global registry commands and the leader from
    /// any WPF window. Runs only when nothing dialog-local handled the key.
    /// </summary>
    private static void AnyWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var kc = _globalRoutingOwner;
        if (kc == null || e.Handled) return;
        var k = WpfKeyConverter.ToWinFormsKeys(e);
        if (k == Keys.None) return;
        // Stash the keystroke's origin for handlers that need to know which
        // element the operator is on (Ctrl+F1) — see _dispatchOriginalSource.
        _dispatchOriginalSource = e.OriginalSource as System.Windows.DependencyObject;
        try
        {
            if (kc.WithKeyRepeat(e.IsRepeat, () => kc.DispatchFromDialogWindow(k)))
                e.Handled = true;
        }
        finally
        {
            _dispatchOriginalSource = null;
        }
    }

    /// <summary>
    /// The dialog-side dispatch core. Consumes: leader and value-layer keys
    /// while armed, the Ctrl+J trigger, and chords bound to a Global-scope
    /// registry command (message keys excluded — see region comment).
    /// Returns false for everything else so the key stays with the dialog.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The message-key exclusion was re-examined per surface in Sprint 48
    /// Track A (#151) and KEPT, for both payload kinds.</b> It bites only
    /// WPF dialog windows — Settings, the Audio Workshop, the editors — which
    /// are places an operator went to change something, and a message key
    /// that transmits from inside one of them is the hazard the exclusion
    /// names; a voice message now KEYS the radio, which makes it more so.
    /// </para>
    /// <para>
    /// Every surface a contest operator's hands are on gets the keys by a
    /// different road, verified by reading: Home and the logging pane are
    /// the main window and go through <see cref="DoCommand(Keys)"/>; the
    /// WinForms full log form (<c>LogEntry</c>) copies the message entries
    /// into its own key table because the macro constructor sets
    /// <c>UseWhenLogging</c>, and dispatches them from its own KeyDown; and
    /// a logger such as N3FJP is reached only by a global hook, which is
    /// Sprint 48 Track B's and never passes through here at all.
    /// </para>
    /// </remarks>
    internal bool DispatchFromDialogWindow(Keys k)
    {
        // Ignore bare modifier presses (same filter as DoCommand).
        int code = (int)(k & Keys.KeyCode);
        if (code == (int)Keys.Menu || code == (int)Keys.ControlKey ||
            code == (int)Keys.ShiftKey || code == 0)
            return false;

        // Armed modes own their follow-on keys wherever focus lives —
        // this is what makes the Ctrl+J mic check usable from inside the
        // Audio Workshop, precisely where an operator rides mic gain.
        if (_leaderKeyActive || _valueLayer != null)
        {
            // Sprint 44 Track K: while a key help surface is open, a persistent
            // mode does not take the surface's keys on the bubble path either
            // — same rule as the preview handler, stated for the path a dialog
            // reaches when it leaves a key unhandled. Ctrl+J itself still
            // arms, and an armed leader still fires.
            if (KeyHelpSurfaces.IsOpen && !_leaderKeyActive && k != (Keys.J | Keys.Control))
                return false;
            return DoCommand(k, fromDialog: true);
        }

        // Help-armed (#303) claims only the three keys that lead out of the
        // layer. The preview handler above normally gets there first and
        // releases the state on anything else; this is the same rule stated
        // again for the bubble path, so a dialog that swallowed the preview
        // cannot leave the layer armed behind it.
        if (_leaderHelpArmed)
        {
            if (k == Keys.Escape || IsLeaderHelpKey(k) || IsNearMissChord(k)) return DoCommand(k);
            _leaderHelpArmed = false;
        }

        // The leader trigger itself.
        if (k == (Keys.J | Keys.Control))
            return DoCommand(k);

        // Global-scope registry bindings only.
        if (!KeyDictionary.TryGetValue(k, out var entries)) return false;
        KeyTableEntry? global = null;
        foreach (var item in entries)
        {
            if (item.Scope == KeyScope.Global && item.KeyType != KeyTypes.CWText)
            {
                global = item;
                break;
            }
        }
        if (global == null) return false;

        CommandId = global.KeyDef.Id;
        _context.Trace("DispatchFromDialogWindow:" + CommandId);
        try
        {
            global.Handler?.Invoke();
        }
        catch (Exception ex)
        {
            _context.Trace("DispatchFromDialogWindow:" + ex.Message);
        }
        return true; // consumed — suppresses mnemonic matching too
    }

    // ────────────────────────────────────────────────────────────────
    //  Current keys and help text
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Get the current key table entries (commands, log fields, and CW messages).
    /// </summary>
    public KeyTableEntry[] CurrentKeys()
    {
        var rv = new List<KeyTableEntry>();
        // KeyTable contains only command and logging keys.
        foreach (var item in KeyTable)
            rv.Add(new KeyTableEntry(item));
        // CW messages.
        if (_cwMessageDefs != null)
        {
            foreach (var def in _cwMessageDefs)
            {
                if (_keydefDictionary.TryGetValue(def.Id, out var item))
                    rv.Add(item);
            }
        }
        return rv.ToArray();
    }

    /// <summary>
    /// Get the keys, key names and actions for commands in KeyTable plus CW macros.
    /// </summary>
    public void HelpText(out KeyDefType[]? keyCommandValues, out KeyDefType[]? keyTextValues,
                           out string[] keyNames, out string[] actions)
    {
        int len = AllKeyDictionaryEntries().Count();
        var commandCol = new List<KeyDefType>();
        var textCol = new List<KeyDefType>();
        keyNames = new string[len];
        actions = new string[len];

        int i = 0;
        // The command and log keys come first.
        foreach (var entries in KeyDictionary.Values)
        {
            foreach (var item in entries)
            {
                if (item.KeyType == KeyTypes.Command || item.KeyType == KeyTypes.Log)
                {
                    commandCol.Add(new KeyDefType(item.KeyDef.Key, item.KeyDef.Id));
                    keyNames[i] = _context.FormatKey(item.KeyDef.Key);
                    actions[i] = item.HelpText;
                    i++;
                }
            }
        }

        // CW text entries.
        var cwText = _context.GetCWText();
        foreach (var entries in KeyDictionary.Values)
        {
            foreach (var item in entries)
            {
                if (item.KeyType != KeyTypes.Command && item.KeyType != KeyTypes.Log)
                {
                    int j = i - commandCol.Count;
                    if (j >= 0 && j < cwText.Length && _cwMessageDefs != null)
                    {
                        var m = cwText[j];
                        textCol.Add(new KeyDefType(m.Key, _cwMessageDefs[j].Id));
                        keyNames[i] = _context.FormatKey(m.Key);
                        actions[i] = "Message: " + m.Label;
                        i++;
                    }
                }
            }
        }

        keyCommandValues = commandCol.Count > 0 ? commandCol.ToArray() : null;
        keyTextValues = textCol.Count > 0 ? textCol.ToArray() : null;
    }

    /// <summary>
    /// Get the key names and actions (simplified overload).
    /// </summary>
    public void HelpText(out string[] keyNames, out string[] actions)
    {
        HelpText(out _, out _, out keyNames, out actions);
    }

    // ────────────────────────────────────────────────────────────────
    //  CW message handling
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Update the dictionaries with new CW text messages.
    /// </summary>
    public void UpdateCWText()
    {
        var cwText = _context.GetCWText();
        if (_cwMessageDefs != null)
        {
            // Remove old dictionary entries.
            foreach (var def in _cwMessageDefs)
            {
                _keydefDictionary.Remove(def.Id);
                if (KeyDictionary.TryGetValue(def.Key, out var entries))
                {
                    entries.RemoveAll(e => e.KeyType == KeyTypes.CWText);
                    if (entries.Count == 0) KeyDictionary.Remove(def.Key);
                }
            }
        }

        // Remake the CWMessageDefs array, and update the dictionaries.
        _cwMessageDefs = new KeyDefType[cwText.Length];
        for (int i = 0; i < cwText.Length; i++)
        {
            _cwMessageDefs[i] = new KeyDefType(cwText[i].Key, (CommandValues)(KeyCommandConstants.FirstMessageCommandValue + i));
            var item = new KeyTableEntry(_cwMessageDefs[i].Id, KeyTypes.CWText, SendCWMessage, cwText[i].Label, FunctionGroups.CwMessage);
            item.KeyDef.Key = _cwMessageDefs[i].Key;
            AddToKeydefDictionary(item);
            AddToKeyDictionary(item);
        }
    }

    /// <summary>
    /// Update the dictionaries with new CW text (overload accepting new keys from DefineKeys).
    /// </summary>
    public void UpdateCWText(KeyDefType[] items)
    {
        var cwText = _context.GetCWText();
        for (int i = 0; i < items.Length; i++)
            cwText[i].Key = items[i].Key;
        UpdateCWText();
    }

    /// <summary>For tests: stands in for <see cref="FlexBase.CwSendWouldBeDropped"/>, which a bare rig reads as true.</summary>
    internal static Func<FlexBase, bool>? CwBreakInDropOverride { get; set; }

    /// <summary>For tests: stands in for <see cref="FlexBase.TransmitSliceIsInCw"/>, which a bare rig reads as null.</summary>
    internal static Func<FlexBase, bool?>? CwTransmitSliceIsCwOverride { get; set; }

    /// <summary>
    /// A message key. The slot holds the message; the radio's mode decides
    /// whether that is keyed text or a played recording (Sprint 48 Track A,
    /// #151 — Noel: "we could make it work for voice and CW, same keys").
    /// </summary>
    /// <remarks>
    /// <para>
    /// The branch is <see cref="MessageKeyDispatch.Plan"/>, which is pure and
    /// tested; this method only carries out its answer. CW text goes down the
    /// path it always has — <c>_context.SendCW</c> to the radio's keyer, the
    /// text echoed to the send window. A recording goes to
    /// <see cref="VoiceMessageSender"/>, which keys the radio if nobody has,
    /// plays the file in place of the microphone and unkeys when it ends.
    /// </para>
    /// <para>
    /// A slot with nothing for the current mode says so. Before this, a
    /// message key in a voice mode queued CW text to a keyer that was not
    /// keying, and nothing was said — which to an operator who cannot see
    /// the radio is a key that is broken.
    /// </para>
    /// <para>
    /// Also the handler the WinForms log form installs for these keys
    /// (<c>LogEntry.myKeyCommands</c>), so a message key pressed there takes
    /// the same branch.
    /// </para>
    /// </remarks>
    protected void SendCWMessage()
    {
        int id = (int)CommandId - KeyCommandConstants.FirstMessageCommandValue;
        var cwText = _context.GetCWText();
        if (id < 0 || id >= cwText.Length)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.no_message_at_position"),
                Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.MessageKey);
            return;
        }

        var item = cwText[id];
        string label = item.Label ?? "";
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            LeaderNoRadio();
            return;
        }

        string mode = rig.Mode ?? "";
        switch (MessageKeyDispatch.Plan(item, mode))
        {
            case MessageKeyAction.SendCw:
            {
                // A tune carrier or ATU cycle of ours is up (#860): the voice
                // message keys ask this first, and a CW message is asked the
                // same, so nothing is sent, shown or said as sending (#1364).
                if (TuneDoors.Up(rig))
                {
                    _context.Trace("SendCWMessage: the message key \"" + label + "\" was refused under tune; nothing sent, shown or said as sending");
                    TuneDoors.RefuseCwMessage();
                    break;
                }
                // The hold after a reflected-power cut (#571; Opus N2). The
                // rig's SendCW refuses inside the window too, but it returns
                // its answer through a delegate that discards it, and this
                // method would then show the message as sent and say "Sending".
                // So the hold is asked HERE, before anything is sent, shown or
                // said; it speaks the refusal itself. Same route as the voice
                // message keys.
                PttSafetyController ptt = Dialogs.AudioWorkshopDialog.PttControllerSource?.Invoke();
                if (ptt != null && ptt.RefuseIfHeldAfterCut("a CW message"))
                {
                    _context.Trace("SendCWMessage: the message key \"" + label + "\" was refused by the hold after the reflected-power cut; nothing sent, shown or said as sending");
                    break;
                }
                // A rig reading 0 watts (#859), asked here for the same reason.
                if (ZeroPowerDoors.RefuseTransmitPress(rig, "a CW message")) break;
                // Another station holds this radio's transmitter (#911), asked
                // as push to talk asks it (#1364). The rig's Transmit follows
                // any client's interlock, and the keyer sends whenever it reads
                // true, so without this a CW message would go to the keyer over
                // someone else's carrier. The controller speaks the refusal.
                if (ptt != null && ptt.RefuseWhileAnotherStationTransmits("a CW message"))
                {
                    _context.Trace("SendCWMessage: the message key \"" + label + "\" was refused: another station is transmitting on this radio; nothing sent, shown or said as sending");
                    break;
                }
                // The transmit rules (#1307, repair round 1 of junk box batch 31),
                // for the same reason: the rig's SendCW refuses, its answer is
                // discarded, and this would then show the message and say
                // "Sending". With no PTT controller the radio's judge is asked
                // itself, never skipped.
                if (ZeroPowerDoors.TransmitRulesRefusalAt(ptt, rig) is { } rulesRefusal)
                {
                    _context.Trace("SendCWMessage: the message key \"" + label + "\" was refused by the transmit rules; nothing sent, shown or said as sending");
                    Radios.ScreenReaderOutput.Speak(rulesRefusal, Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                        subject: Radios.Speech.SpeechSubject.MessageKey);
                    EarconPlayer.Warning2Beep();
                    break;
                }
                // The keyer sends only while the radio transmits or break-in is
                // on (FlexBase.CwSendWouldBeDropped, which the send itself asks
                // again on the radio's thread). With both off nothing would go
                // out, so this says so instead of "Sending" (#1364).
                if (CwBreakInDropOverride?.Invoke(rig) ?? rig.CwSendWouldBeDropped)
                {
                    EarconPlayer.Warning2Beep();
                    // The break-in the keyer reads is the TRANSMIT slice's: in
                    // any other mode FlexBase.Vox reads simple VOX, and with no
                    // transmit slice of ours it reads off. So the cause is said
                    // from the transmit slice's mode, not the receive slice's
                    // (#1364, repair round 1). The condition is unchanged: the
                    // door still refuses exactly what the keyer would drop.
                    bool? txCw = CwTransmitSliceIsCwOverride != null
                        ? CwTransmitSliceIsCwOverride(rig)
                        : rig.TransmitSliceIsInCw;
                    if (txCw == true)
                    {
                        _context.Trace("SendCWMessage: the message key \"" + label + "\" was not sent: CW break-in is off and the radio is not transmitting");
                        // DRAFT PROSE (#1364): awaiting Codex and Noel.
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.not_sent_break_in_off"),
                            Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                            subject: Radios.Speech.SpeechSubject.MessageKey);
                    }
                    else if (txCw == false)
                    {
                        _context.Trace("SendCWMessage: the message key \"" + label + "\" was not sent: the transmit slice is not in CW and the radio is not transmitting");
                        // DRAFT PROSE (#1364, repair round 1): awaiting Codex and Noel.
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.not_sent_transmit_slice_not_cw"),
                            Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                            subject: Radios.Speech.SpeechSubject.MessageKey);
                    }
                    else
                    {
                        _context.Trace("SendCWMessage: the message key \"" + label + "\" was not sent: this station has no transmit slice");
                        // DRAFT PROSE (#1364, repair round 1): awaiting Codex and Noel.
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.not_sent_no_transmit_slice"),
                            Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                            subject: Radios.Speech.SpeechSubject.MessageKey);
                    }
                    break;
                }
                string msg = item.Message;
                if (msg.Length > 0 && msg[^1] != ' ')
                    msg += " ";
                // Shown and said only when the rig queued it (#1364): its own
                // refusals speak for themselves, and a refused message is not sent.
                if (!_context.SendCW(msg))
                {
                    _context.Trace("SendCWMessage: the message key \"" + label + "\" was not queued by the radio; nothing shown or said as sending");
                    break;
                }
                _context.WriteTextX(1, msg, 0, false); // WindowIDs.SendDataOut = 1
                if (!string.IsNullOrEmpty(label))
                    Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.cw.sending", ("label", label)),
                        Radios.Speech.SpeechIntent.Queue, Radios.VerbosityLevel.Terse,
                        subject: Radios.Speech.SpeechSubject.MessageKey);
                break;
            }

            case MessageKeyAction.SendVoice:
                VoiceMessageSender.Send(rig, item);
                break;

            case MessageKeyAction.NothingForCw:
                EarconPlayer.Warning2Beep();
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("settings.cw.no_text_for_cw", ("label", label)),
                    Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                    subject: Radios.Speech.SpeechSubject.MessageKey);
                break;

            case MessageKeyAction.NothingForVoice:
                EarconPlayer.Warning2Beep();
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("settings.cw.no_recording_for_voice",
                        ("label", label), ("mode", string.IsNullOrEmpty(mode) ? "an unknown mode" : Radios.ModeWords.Spoken(mode))),
                    Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Critical,
                    subject: Radios.Speech.SpeechSubject.MessageKey);
                break;
        }
    }

    // ────────────────────────────────────────────────────────────────
    //  Leader Key System
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Dispatch the second key after Ctrl+J leader key activation.
    /// Always consumes the key — invalid keys get an error earcon.
    /// </summary>
    private bool DoLeaderCommand(Keys k)
    {
        var rig = _context.GetRigControl();

        // Trace every leader follow-on. "I pressed Ctrl+J and then something
        // and nothing happened" is a report we get, and until now the leader
        // layer was the one dispatch path that left no trace at all — so a
        // diagnostic capture of the exact complaint contained no evidence of
        // it. Both arms are needed: this line says the chord arrived, and the
        // default case below says it arrived and meant nothing.
        _context.Trace("Leader:" + k);

        // THE FOUR TIERS (#515, Noel's ruling of 2026-09-02) — every arm
        // below sits on the tier the grammar derives for it, or carries a
        // comment saying why it cannot yet. The arms are NOT grouped by
        // tier here, on purpose: this switch is the one region every track
        // that adds a chord has to touch, and a wholesale reorder turns
        // every one of those merges into a conflict. The derivable views
        // are KeyInventory.LeaderCommands (grouped by tier, which is what H
        // lists and both help pages walk) and the explorer tree, which sorts
        // by tier for you.
        //
        //   plain letter  — OPENS A LAYER: A audio, F filter, N noise, T tuning,
        //                   B band. M is ruled for the mode layer and is free,
        //                   waiting for it.
        //   Shift+letter  — JUMPS TO THAT SLICE, A to H, from anywhere.
        //   Ctrl+letter   — TOGGLES the thing whose initial it is.
        //   Alt+letter    — an ACTION that is neither: speak, open, send,
        //                   capture.
        //   digit         — a fifth tier, reserved for the message library
        //                   (Sprint 48): JJ key 1 sends message 1, bare
        //                   digits only, top level only. See
        //                   JjKeyGrammarTests for the rules it must keep.
        //
        // Still outside the grammar, each with the reason at its arm: the
        // Ctrl chords that are not toggles (Ctrl+C copy, Ctrl+F frequency),
        // and the Alt+P door into the audio layer. The last plain-letter
        // toggle, D for tuning speech debounce, moved into the tuning layer
        // as its Ctrl+D (#1429 step 7, Q5).
        // The Shift tier carries NO debt since Sprint 48 Track F — every
        // Shift+letter is a slice jump, here as inside every layer.
        // JjKeyGrammarTests holds that list in both directions, so it can
        // only shrink.
        switch (k)
        {
            // JJ key N — the noise layer (#518; ruled by Noel 2026-10-05, and
            // "no second door" on 2026-10-10). The ten noise switches that
            // sat at this level across all four tiers — Ctrl+N, Ctrl+B,
            // Ctrl+W, Ctrl+R, Ctrl+A, plain S and P, Shift+N, Shift+R,
            // Shift+S — are its residents now, one letter each; see
            // EnterNoiseLayer for the letters and why they are provisional.
            // Alt+N (the tracking notch manager) and Alt+Q (the profile
            // capture) are actions, not switches, and stay on the Alt tier.
            case Keys.N:
                EnterNoiseLayer();
                break;

            // DSP controls track (2026-08-11): Q = capture a noise profile
            // for PC Spectral NR — Q for "quiet", the thing you're capturing
            // (hams may prefer to read it as QRN). Press the chord again
            // while the capture runs to cancel it. The narrator speaks start,
            // each second, and the result; a completed capture auto-saves and
            // is reloaded on the next connect. Works on every radio — the
            // pipeline runs on this computer.
            //
            // Alt+Q since Sprint 48 Track C: a capture is an ACTION, and
            // #515 names this very chord as the Alt tier's example. It was
            // plain Q; a plain letter opens a layer now.
            case Keys.Q | Keys.Alt:
                {
                    var win = _context.GetMainWindow();
                    var pipeline = win?.FieldsPanel.AudioPipeline;
                    if (rig == null)
                        LeaderNoRadio();
                    else if (pipeline == null)
                    {
                        EarconPlayer.LeaderInvalidTone();
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.pc_pipeline.not_ready"), Radios.VerbosityLevel.Critical);
                    }
                    else
                        NoiseCaptureNarrator.Toggle(rig, pipeline,
                            win?.CurrentAudioConfig?.SpectralSubSampleDuration ?? 3);
                }
                break;

            // Sprint 36 Track C (#271): the QSO signal analyzer — watch a
            // contact's S-meter, then hear what the signal did, QSB and all.
            // Ctrl+Q: a start-or-stop TOGGLE on the letter "QSO" reaches
            // for, which is exactly where the four-tier grammar puts it. The
            // noise capture is Alt+Q, so the two capture chords still sit
            // side by side, one modifier apart, and the modifier says which
            // is the switch and which is the one-shot.
            //
            // A toggle: the same chord stops the capture and speaks the
            // headline; the full report lands under Tools, Signal captures.
            // Runs until told — no auto-stop, ruled 2026-08-26 — and the
            // running-cost registration is what makes that safe (Ctrl+J,
            // Alt+O reports it, thresholds speak up, exit asks about it).
            //
            // No rig gate at the case: STOPPING must work even after the
            // radio has gone away, or a capture could only be ended by
            // exiting. The handler gates starting on its own.
            case Keys.Q | Keys.Control:
                ToggleQsoSignalCaptureFromChord();
                break;

            // #433, 2026-08-31. Don asked for it, Noel scoped it: ONE generic
            // copy rather than a copy button on every report. Ctrl+C is the
            // copy chord everywhere, so it is the copy chord here too - and it
            // is safe on the leader layer, where plain Ctrl+C still belongs to
            // whatever control has focus.
            //
            // OUTSIDE THE GRAMMAR BY DESIGN, and this is the one exception
            // worth keeping: Ctrl is the toggle tier (#515) and copying is
            // an action, but "Ctrl+C copies" is a rule an operator derived
            // from Windows long before this layer existed, and a derivable
            // map is the whole point. Our grammar yields to the wider one.
            // The compander, whose initial is C, has its switch inside the
            // audio layer beside its level (Ctrl+J, A, Ctrl+C) — a layer is
            // its own namespace, so the Windows rule costs nothing there.
            // Recorded in JjKeyGrammarTests.CtrlTierActionDebt.
            //
            // No rig gate: what was said is ours, not the radio's, and copying
            // it must work after the radio has gone away - which is exactly
            // when somebody wants to paste the error into a message.
            case Keys.C | Keys.Control:
                CopyRecentMessageHandler();
                break;

            // Sprint 38 Track C (#337): switch the S-meter between S-units and
            // dBm, for this radio, remembered. Ctrl+S because the chord ECHOES
            // the key it relates to — Ctrl+S reads the S-meter, Ctrl+J then
            // Ctrl+S changes what it reads in — and because Ctrl+Shift+S, the
            // obvious flat alternative, is SpeakStatus.
            //
            // This chord took a ONE-SHOT dBm reading for one day (#306, Sprint
            // 37 Track G). Noel ruled the second reading out of scope on
            // 2026-08-28 after talking to Don, so the chord is now the toggle
            // he remembered having and could not reach.
            //
            // Plain S and Shift+S were the radio's and the PC's spectral NR
            // until Sprint 48 Track F moved both into the noise layer (JJ key
            // N), so this chord no longer sits one modifier from two unrelated
            // DSP toggles. A bare S here is now a near-miss that names THIS
            // chord — which is the wrong answer for a hand that learned the
            // old map and wanted the spectral reducer; see the Track F report.
            //
            // No rig gate at the case: the handler speaks the no-radio message
            // itself, the same one Ctrl+S gives, rather than the generic
            // leader one.
            case Keys.S | Keys.Control:
                SmeterDisplayHandler();
                break;

            // JJ key A — the audio layer (#514, #515). Under the four-tier
            // grammar a plain letter opens a layer, and A is ruled for audio.
            // Auto Notch, which held plain A, is on Ctrl+A below. The layer
            // itself is Sprint 44 Track I's, wired here by the integration
            // pass: neither track could do it from inside its own worktree,
            // and a layer with no door is a complete feature nobody can reach.
            case Keys.A:
                EnterAudioLayer(onPan: false);
                break;

            // ── Audio Arc Track A (2026-08-11): "adjust how I sound and what
            // I hear" joins the leader. V enters the persistent volume mode;
            // C and Shift+P are the TX-processing toggles (their LEVELS live
            // inside volume mode as targets C and S).
            //
            // V is a second door to the audio layer, the same one A opens. A
            // plain letter opening a layer is what the grammar says, so this
            // is conformant and merely redundant (#515, addition of
            // 2026-10-01). Kept as a courtesy to the fingers that learned it,
            // under #513's rule: a courtesy, not a commitment, and it goes
            // the day V is wanted for a layer of its own.
            case Keys.V:
                if (rig == null) LeaderNoRadio();
                else EnterVolumeMode();
                break;

            // Sprint 37 Track C (#304): Alt+P enters pan mode — the value
            // sub-layer pattern (#305), proven on pan. Plain P is the Audio
            // Peak Filter and Shift+P the Speech Processor. Ctrl+P was skipped
            // here in Sprint 37 because flat Ctrl+P is the FREQUENCY panning
            // field and the two share only a word; #513 has since put PC
            // audio on Ctrl+P by ruling, which settles it.
            //
            // OUTSIDE THE GRAMMAR, and it cannot be brought in: it opens a
            // layer, and only a plain letter does that (#515). Pan landed
            // inside the audio layer (#514, Sprint 44 Track I) — JJ key A,
            // then P — so this door is a courtesy to the fingers that knew
            // pan mode, under #513's rule that a courtesy is not a
            // commitment. Retiring it is Noel's call, not a track's; it is
            // recorded in JjKeyGrammarTests.AltTierLayerDebt so the day it
            // goes, the test says the debt is paid.
            case Keys.P | Keys.Alt:
                EnterPanMode();
                break;

            // Audio Arc Keys Track (2026-08-11): K = mic check ("mic check,
            // one two"), the binding an operator rides while adjusting gain.
            // Speaks ONLY the verdict and level — no transmit-status preamble.
            //
            // Alt+K since Sprint 48 Track C: it speaks and changes nothing,
            // so it is an action on the Alt tier (#515). It was plain K.
            case Keys.K | Keys.Alt:
                SpeakMicCheck();
                break;

            // Ctrl+G = the TX test-tone Generator, arm or disarm. Track C of
            // the Audio Arc built the engine on FlexBase and deliberately
            // added no hotkey because the keys track owned the key surface.
            // Arm-or-disarm is a toggle, G is its initial, so the Ctrl tier
            // (Sprint 48 Track C; it was plain G). Noel's own press of
            // 2026-08-23 — Ctrl+G, meaning the tone — is now simply the chord.
            // F and D are occupied; X for dupleX is free on the toggle tier.
            case Keys.X | Keys.Control:
                _ = FullDuplexControl.ToggleAsync(rig as FlexBase);
                break;

            case Keys.G | Keys.Control:
                ToggleTxTone();
                break;

            // THREE SWITCHES LEFT THIS LEVEL FOR THE AUDIO LAYER in Sprint 48
            // Track F — plain C (compander), Shift+P (speech processor) and
            // Ctrl+P (PC audio on or off). Noel's ruling of 2026-10-05 (#518):
            // the audio layer holds the ON/OFF switch for anything whose LEVEL
            // it already holds, and the top-level copy goes. The compander's
            // level was already on C in there, the processor's mode on S, and
            // PC audio's level on O with its switch on Ctrl+P beside it — so
            // the first two gained a switch beside their level, and the third
            // was a second door into one toggle. The chords inside the layer
            // are Ctrl+C, Ctrl+S and Ctrl+P; see EnterAudioLayer. #513's
            // ruling that P means PC audio is kept there, not here.
            //
            // The reasons each had camped here are in the history of this
            // file: Ctrl+C is copy at this level by the Windows convention
            // (#433, the arm above), and P and S were both spent on the Ctrl
            // tier. Nothing was wrong with those reasons; the room next door
            // was simply the right one, and it was half empty.

            // Ctrl+F = enter a frequency. OUTSIDE THE GRAMMAR, deliberately
            // left: it is an action, so the Alt tier's. Alt+F was held free
            // for #515's UNRULED proposal that the Alt tier could mean "speak
            // it" (Alt+F speaks the filter), and on 2026-10-24 Noel spent it
            // on the recordings dialog instead (15:50, "yeah that's fine",
            // with that background put to him at 15:52). So frequency entry
            // has no Alt+F to move to, and the "speak it" idea, if ruled,
            // needs another chord for the filter. It blocks no toggle:
            // nothing toggleable has the initial F. Recorded in
            // JjKeyGrammarTests.CtrlTierActionDebt.
            case Keys.F | Keys.Control:
                OpenFrequencyBox();
                break;

            // JJ key F — the filter layer (#512, #516). Plain F spoke the TX
            // filter width and Shift+F the RX width until Sprint 44; both
            // readouts move INSIDE the layer, on its S key, and that freed
            // Shift+F for slice F (#504 — in the slice row below). The layer
            // itself is Sprint 44 Track I's, wired here by the integration
            // pass. The RX width still answers to the flat Ctrl+Alt+F as well,
            // and the TX width to the Radio menu's Read TX Filter item.
            case Keys.F:
                EnterFilterLayer();
                break;

            // JJ key, then the Home key: go Home (#1429 step 7, design 6; ruled
            // by Noel 2026-12-16 17:32, Q5). The JJ key route to F2's "Go to
            // Home", derivable from the key's own name. Not a letter, so it is
            // declared in JjKeyGrammarTests.NonLetterArms.
            case Keys.Home:
                LeaderGoHome();
                break;

            // JJ key T — the tuning layer (#518, the letter ruled 2026-11-09
            // 20:42; the contents ruled 2026-12-16 17:32, Q5, #1429 step 7).
            // Tuning speech debounce, which sat on plain D here because Ctrl+D
            // is the detailed capture, is its Ctrl+D now.
            case Keys.T:
                EnterTuningLayer();
                break;

            // JJ key B — the band layer (#1429 step 7, design 9.4; ruled by
            // Noel 2026-12-16 17:32, Q5). Shift+B is the jump to slice B and
            // is not touched.
            case Keys.B:
                EnterBandLayer();
                break;

            // JJ key M — the mode layer (#518; its keys ruled 2026-10-05 and
            // 2026-12-27). The memories dialog left the letter for Alt+M in
            // Sprint 48.
            case Keys.M:
                EnterModeLayer();
                break;

            // Ctrl+L = Logging mode, on or off. A switch on its own initial,
            // here since 4.3 instead of on Ctrl+Shift+L (#362, ruled by Noel
            // 2026-12-27 13:09). Works with no radio, as logging does.
            case Keys.L | Keys.Control:
                ToggleLoggingModeHandler();
                break;

            // Ctrl+D = Diagnostics: start or stop a detailed capture from
            // anywhere, including from inside whatever dialog is misbehaving.
            //
            // Ctrl+D rather than plain D because plain D has been tuning speech
            // debounce since before the diagnostic-log design was written; and
            // rather than Shift+D because that sits inside the Shift+A-Shift+H
            // slice-jump range. Ctrl+F (enter a frequency) is the in-layer
            // precedent for a Ctrl-modified follow-on key.
            //
            // Works with no radio connected on purpose — "it will not connect"
            // is precisely the problem worth capturing.
            case Keys.D | Keys.Control:
                ToggleDetailedCaptureFromChord();
                break;

            // Alt+R = Recorded problems: read everything that has gone wrong
            // this session. The other half of Ctrl+D — that one starts
            // recording evidence, this one reads what already went wrong.
            //
            // Alt+R since Sprint 48 Track C. It was Ctrl+R from Sprint 31,
            // chosen then because Ctrl+R was "the only free R in the layer";
            // under the grammar reading a list is an ACTION, so it belongs on
            // the Alt tier, and giving up Ctrl+R let On-Radio Neural NR — a
            // toggle whose initial is R — take the chord the grammar derives
            // for it. The diagnostics family is now Ctrl+D (record), Alt+R
            // (read what went wrong), Alt+O (read what is running): one
            // switch and two readouts, and the modifier says which is which.
            //
            // Works with no radio connected on purpose: a connect that failed
            // is the commonest reason to press this, and by definition there is
            // no radio when it happens.
            case Keys.R | Keys.Alt:
                ShowRecordedProblemsFromChord();
                break;

            // Alt+O = what is On — the on-demand read of the running-cost
            // register (#253). Third member of the diagnostics family: Ctrl+D
            // starts recording evidence, Alt+R reads what went wrong, and this
            // one answers "what is running and costing me something right
            // now". It speaks and changes nothing, so the Alt tier (Sprint 48
            // Track C; it was plain O, chosen when O was free in every form).
            //
            // Works with no radio connected on purpose. Every registrant is a
            // property of THIS APPLICATION, not of the radio, and instrumentation
            // left running through a failed connect is exactly the case worth
            // asking about.
            case Keys.O | Keys.Alt:
                SpeakRunningCostsFromChord();
                break;

            // Alt+L = log statistics, spoken. An action on the Alt tier
            // (Sprint 48 Track C; it was plain L, and Ctrl+Shift+T before
            // that). Alt+L is the chord that shipped dead at the FLAT level
            // on 2026-08-13; here WpfKeyConverter has already resolved
            // Key.System, so what arrives is a proper Keys.L | Keys.Alt —
            // the same path Alt+V has ridden since #269. Press it anyway.
            case Keys.L | Keys.Alt:
                _context.LogStats();
                EarconPlayer.ConfirmTone();
                break;

            // Alt+M = the Flex memories dialog. Opening a dialog is an action
            // (Sprint 48 Track C; it was plain M, the mode layer's now).
            case Keys.M | Keys.Alt:
                if (rig == null) LeaderNoRadio();
                else _context.DisplayMemory();
                break;

            // The recorder (#787, Tape Deck track 2). Record and play are
            // switches, so the Ctrl tier on their own initials, R and P — both
            // free at this level since Sprint 48 Track F moved Neural NR into
            // the noise layer and PC audio into the audio layer. At the TOP
            // level, not in a layer, because record and play are everyday
            // actions and #515 rules that frequency is what earns a place here
            // ("Mute is a top-level kind of thing").
            //
            // The computer's JJ-key recorder is the Ctrl+Shift form of each: #515's
            // 2026-10-05 ruling admits Ctrl+Shift as the VARIANT of the Ctrl
            // feature, for true siblings that share an initial — and record
            // to file IS record, from the other recorder (two controls, Noel
            // 2026-10-21 11:00). JjKeyGrammarTests.CtrlShiftVariants declares
            // each and holds that its Ctrl twin exists.
            //
            // Acting on the ACTIVE slice (Noel, 2026-10-21 08:59). No rig gate
            // at the case: RecorderControls speaks every refusal itself, and
            // stopping a computer recording must work with no radio.
            case Keys.R | Keys.Control:
                RecordActiveSliceHandler();
                break;
            case Keys.P | Keys.Control:
                PlayActiveSliceHandler();
                break;
            case Keys.R | Keys.Control | Keys.Shift:
                RecordToFileHandler();
                break;
            case Keys.P | Keys.Control | Keys.Shift:
                PlayFromComputerHandler();
                break;

            // Ctrl+K = the VOX send box on or off (#835; Noel, 2026-10-27
            // 20:49: "ctrl+k is fine"). K for key: with it on and VOX on, a
            // send keys the radio itself. A toggle, so the Ctrl tier.
            case Keys.K | Keys.Control:
                ToggleVoxSendBoxHandler();
                break;

            // Ctrl+T = meter tones on or off (Sprint 24 Phase 6). A toggle on
            // its own initial (Sprint 48 Track C; it was plain T). The flat
            // Ctrl+Alt+M is the same switch and says the same words.
            case Keys.T | Keys.Control:
                ToggleMeterTonesGlobalHandler();
                break;

            // Ctrl+E = alert sounds, the earcons, on or off (Sprint 25 Phase
            // 4). A toggle, so the Ctrl tier; E for Earcons, the feature's
            // own name everywhere in the app (the Earcon Explorer, the earcon
            // settings), with "alert sounds" as the plain-English gloss. Its
            // other initial, A for alert, is Auto Notch. It was Shift+T —
            // "the other one of the T pair", the pre-grammar Shift meaning
            // that #512 dissolved — and T is meter tones' initial, not this
            // one's. The one move in Sprint 48 Track C that involved a choice
            // of initial rather than a derivation; Noel vetoes by ear.
            case Keys.E | Keys.Control:
                ToggleEarconMute();
                break;

            // Alt+E = Echo the recent CW notifications (#153, Sprint 33
            // Track F).
            //
            // In the leader layer rather than as a flat chord, and not only
            // because that is the house rule: the flat chord anyone would reach
            // for is Ctrl+Shift+F4, one modifier from the speech repeat on
            // Ctrl+F4 — and it is already taken, by the CW send text box. Every
            // other free flat chord near F4 would have been arbitrary.
            //
            // E because echo, and because E is a single dit — the smallest
            // character in Morse, for the one command in the layer that only
            // ever answers in Morse. Alt because re-sending is an action
            // (Sprint 48 Track C; it was plain E). Shift+E is slice E and
            // Ctrl+E is the earcons toggle, so the three E chords are three
            // verbs on one letter, which is what the tiers are for.
            //
            // Works with no radio on purpose. The history outlives the
            // connection, and "what did that say?" is asked most often just
            // after something went away.
            case Keys.E | Keys.Alt:
                RepeatLastCwHandler();
                break;

            // #269. V for Version, Alt to clear the collision — bare V has been
            // volume mode since the Audio Arc, and it is not moving.
            //
            // ALT ON THIS PATH IS SAFE, and that is a checked claim rather than
            // an assumption. WPF reports Key.System when Alt is held and hides
            // the real key in e.SystemKey, which is how the Alt+L binding of
            // 2026-08-13 shipped completely dead. WpfKeyConverter resolves it
            // before this switch ever sees the press (`e.Key == Key.System ?
            // e.SystemKey : e.Key`), so what arrives here is a proper
            // Keys.V | Keys.Alt. Ctrl+D, Ctrl+F and Ctrl+R are the in-layer
            // precedent for a modified follow-on key; this is the first Alt one.
            //
            // Static verification is necessary and not sufficient: press it.
            case Keys.V | Keys.Alt:
                SpeakVersionHandler();
                break;

            // Sprint 44 Track Q (#154): W for Windows — every window on the
            // screen, the one with the keyboard first. Alt because it is an
            // action under the four-tier grammar (#515); Ctrl+W is the
            // Wideband NB toggle. Works with no radio on purpose: the moment
            // you need it is precisely when nothing is answering you.
            case Keys.W | Keys.Alt:
                ShowWhatIsOnMyScreen();
                break;

            // Sprint 46 Track D (#482): N for Notch — the tracking notch
            // filters, which have been wired to the radio and unreachable by a
            // person since the WinForms dialog was deleted.
            //
            // Alt because opening a manager is an ACTION under the four-tier
            // grammar (#515): it is not a layer, and it is not a toggle. The
            // noise toggles that once shared this letter at the top level —
            // Ctrl+N noise reduction, Shift+N the NR filter, Ctrl+A auto notch
            // — live inside the noise layer since Sprint 48 Track F (JJ key N,
            // then a letter). Plain N opens that layer and Alt+N opens this
            // manager: a modifier changes the VERB, which is what keeps the
            // two apart for an operator who knows the tiers.
            //
            // This does NOT settle #516's open question about where the notch
            // ADJUSTMENT verbs live once a noise layer exists. That is Noel's
            // call and this is a door, not a home — "one idea, two doors" is
            // the rule of threes the grammar is built on.
            case Keys.N | Keys.Alt:
                OpenTrackingNotchesHandler();
                break;

            // Tape Deck track 4 (#787): F for Files — Recorded QSOs, the
            // computer recordings. Ruled by Noel 2026-10-24 15:50 ("yeah
            // that's fine"). Opening a dialog is an action, so the Alt tier,
            // the same tier as Alt+N's notch manager and Alt+M's memories.
            // Plain F stays the filter layer. This spends the Alt+F that
            // #515's unruled "Alt means speak it" proposal used as its
            // example; see the Ctrl+F arm above. Works with no radio.
            case Keys.F | Keys.Alt:
                OpenRecordedQsosHandler();
                break;

            // #835: C for Check — Check your audio, every way of hearing how
            // you sound. Ruled by Noel 2026-10-27 14:59 ("yep that's exactly
            // what I was thinking"). Opening a window is an action, so the Alt
            // tier, beside Alt+M's memories and Alt+W's window list (#515).
            // IT OPENS THE WINDOW AND NEVER STARTS THE CHECK (13:57): a chord
            // that keys the transmitter from anywhere is not something to hand
            // out by default, which is why StartAudioCheck stays unbound.
            // Works with no radio: the window says so, and its sources and
            // levels are reachable regardless.
            case Keys.C | Keys.Alt:
                OpenCheckYourAudioHandler();
                break;

            // Unified takes (#864): T for takes, Play takes. Ruled by Noel
            // 2026-11-07 (C17), with Alt+Shift+T as its flat key. Opening a window is an
            // action, so the Alt tier, beside Alt+C and Alt+F. It opens the
            // window and never starts a check or keys. Works with no radio.
            case Keys.T | Keys.Alt:
                OpenPlayTakesHandler();
                break;

            // The two help doors every layer has (#514, #519): H lists this
            // layer's commands, the slash key opens the JJ key explorer.
            //
            // BOTH arrival forms of the slash key, and the Shift one is the
            // one "?" produces. "?" is Shift+/ on a US keyboard, so it arrives
            // here as Keys.Oem2 | Keys.Shift — this switch carries modifier
            // bits (see the slice-jump row below). A bare Keys.Oem2 case alone
            // therefore never matched, and every "?" fell through to the
            // unknown-command arm from the day it was written until
            // 2026-08-22, while the help text advertised "H or ?" the whole
            // time. Found by Noel pressing it; same family as the Alt+L
            // binding that shipped dead on 2026-08-13: it compiles, it reads
            // correctly, and only the keypress tells you. The physical key
            // means one thing whether or not Shift is down.
            case Keys.Oem2:
            case Keys.Oem2 | Keys.Shift:
                OpenKeyExplorer();
                break;
            case Keys.H:
                LeaderKeyHelp();
                break;

            // The Shift tier (#515): Shift+<letter> jumps to that slice, from
            // any focus position, and means nothing else. All eight, A to H —
            // the letter IS the radio's slice index, so the row is complete by
            // construction, and JjKeyGrammarTests holds it to that.
            //
            // Slice F was missing from this row from the day it was written
            // until Sprint 44 (#504). Shift+F was the RX filter readout, bound
            // earlier in this switch, so it won outright — and the comment
            // here claimed A-H regardless. Only a six-slice radio, a 6700 or
            // 6700R, can reach index 5; neither test radio can, so no bench
            // session would ever have found it. The readout moved into the
            // filter layer (#512) and Shift+F came back for free.
            case Keys.A | Keys.Shift: JumpToSlice(0); break;
            case Keys.B | Keys.Shift: JumpToSlice(1); break;
            case Keys.C | Keys.Shift: JumpToSlice(2); break;
            case Keys.D | Keys.Shift: JumpToSlice(3); break;
            case Keys.E | Keys.Shift: JumpToSlice(4); break;
            case Keys.F | Keys.Shift: JumpToSlice(5); break;
            case Keys.G | Keys.Shift: JumpToSlice(6); break;
            case Keys.H | Keys.Shift: JumpToSlice(7); break;

            default:
                _context.Trace("Leader:no command for " + k);
                EarconPlayer.LeaderInvalidTone();

                // #528: below Chatty the thunk IS the answer and the sentence
                // that follows it at Chatty stays unspoken — the operator who
                // knows what the thunk means turns verbosity down and stops
                // hearing the lesson. The words come back at every level if
                // the thunk cannot sound (earcons off), because a refused key
                // that produces nothing at all is the invisible failure. Only
                // what is SAID changes below: the disarm on a near miss and
                // the arm on an unknown key are the same at every verbosity.
                //
                // #693 (ruled by Noel 2026-10-06 under #695): at Terse a NEAR
                // MISS speaks its short sentence, because a thunk cannot say
                // which key to press instead. An unknown key keeps the rule
                // above. So the question is asked twice, of two predicates
                // that live side by side in RefusalVoice.
                var verbosity = Radios.ScreenReaderOutput.CurrentVerbosity;
                bool toneWillSound = EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations);
                bool toneStandsAlone = Radios.Speech.RefusalVoice.ToneStandsAlone(verbosity, toneWillSound);
                bool nearMissToneStandsAlone = Radios.Speech.RefusalVoice.NearMissToneStandsAlone(verbosity, toneWillSound);

                // #206: a near-miss gets named instead of a dead end. The
                // layer mixes bare, Shift and Ctrl tiers on the same letters
                // (D vs Ctrl+D, Q vs Ctrl+Q), so a slipped modifier is the
                // layer's own most predictable mistake — and the recovery
                // information is already in the inventory. One alternative at
                // most, bare form first.
                //
                // THE CONTRACT OF THIS ARM (#695, ruled 2026-10-05): it NAMES
                // the chord the operator probably meant and never EXECUTES it.
                // Absorbing an unbound Ctrl+letter onto the bare letter was
                // ruled and reversed the same day, because under the grammar
                // (#515) bare and Ctrl mean different KINDS of thing — an
                // unbound Ctrl+M absorbed would OPEN THE MODE LAYER, not toggle
                // something beginning with M. So nothing below this comment
                // dispatches: it traces, sounds, asks the inventory, and
                // speaks. LeaderUnknownKeyTests holds the arm to that list of
                // calls. The sentence is Noel's, ruled 2026-10-06 (#693, in
                // #695's body): working chord first, pressed key last, at both
                // levels, and "isn't assigned" rather than "is not a command",
                // because once #702 lands a free letter is something an
                // operator CAN assign.
                //
                // Say the RECOVERY, at every tier, and nothing else. (This
                // paragraph once credited a ruling "#558" of 2026-09-06; no
                // such task exists in either register file, and #616 records
                // the fabrication. The reasoning stands on its own.)
                // This used to lead with "Ctrl+G is not a command" and gate the
                // useful half behind Chatty, on the reasoning that naming what
                // to press instead is a hint and Terse carries values, not
                // hints. What that produced was a Terse operator hearing only
                // the half they already knew — the refusal earcon had told them
                // the key did nothing a moment earlier. The engine was
                // describing itself, which is the same defect as "nothing
                // picked" and the pan words scale.
                if (KeyInventory.TryFindLeaderNearMiss(k, out Keys nearChord, out string nearKey, out string nearWhat,
                        out Keys secondChord, out string secondKey, out string secondWhat))
                {
                    // #693: the layer STAYS ARMED after a near miss, for H, the
                    // slash key, Escape and the chord it named, so recovering
                    // from a slip costs the one chord. #303 once confined the
                    // arm to the unknown-key branch because the near miss said
                    // nothing about help; Noel's Chatty sentence names JJ H,
                    // so the mode is now told and the two branches converge.
                    // Like the unknown-key arm, it is OUTSIDE the verbosity
                    // gate: verbosity changes what is said, never what happens.
                    _leaderHelpArmed = true;
                    _leaderNearMissChord = nearChord;
                    _leaderNearMissSecondChord = secondChord;

                    if (!nearMissToneStandsAlone)
                    {
                        // DRAFT PROSE (#835): awaiting Noel (the two-chord form;
                        // naming both is ruled, 2026-10-28 21:25).
                        Radios.ScreenReaderOutput.Speak(
                            Radios.Lexicon.Get(secondChord != Keys.None ? "leader.near_miss_two" : "leader.near_miss", verbosity,
                                ("pressed", KeyManifest.FormatKey(k)),
                                ("alt", nearKey), ("what", nearWhat),
                                ("alt2", secondKey), ("what2", secondWhat)),
                            Radios.Speech.SpeechIntent.Interrupt,
                            Radios.VerbosityLevel.Critical,
                            subject: Radios.Speech.SpeechSubject.JjKeyHelp);
                    }
                }
                else
                {
                    // #303. The layer stays armed for H, the slash key and
                    // Escape, because the sentence below says so — and, below
                    // Chatty, the thunk that sentence taught (#528). The arm
                    // is deliberately OUTSIDE the verbosity gate. An unknown
                    // key names no chord, so none is accepted.
                    _leaderHelpArmed = true;
                    _leaderNearMissChord = Keys.None;
                    _leaderNearMissSecondChord = Keys.None;

                    // Verbosity picks the wording. Terse: "H for the list."
                    // Chatty adds the slash key and what it opens. Both name
                    // the KEYSTROKE and never the glyph — a literal "?" may
                    // not be voiced at all with punctuation set low, which
                    // would silently drop the very key being recommended.
                    // Tagged Critical on purpose: when this speaks at all it
                    // is because the thunk could not, and a sticky mode with
                    // no stated exit is the trap #303 exists to close.
                    if (!toneStandsAlone)
                    {
                        Radios.ScreenReaderOutput.Speak(
                            Radios.Lexicon.Get("leader.unknown_key",
                                Radios.ScreenReaderOutput.CurrentVerbosity),
                            Radios.Speech.SpeechIntent.Interrupt,
                            Radios.VerbosityLevel.Critical,
                            subject: Radios.Speech.SpeechSubject.JjKeyHelp);
                    }
                }
                break;
        }

        return true; // Always consume the key in leader mode
    }

    /// <summary>
    /// Universal slice-jump target. The parameter is the RADIO slice index
    /// (0 = A, 1 = B, ...) — the letter IS the identity, so Shift+D always
    /// means radio slice D. It is resolved to a list position through
    /// SliceIndexToVFO, never used as a position directly: after slice
    /// create/release churn, position and letter diverge, and the old
    /// positional jump activated whatever sat at that position while
    /// announcing a fabricated letter. Announces via speech + earcon and
    /// sets RXVFO without disturbing the current keyboard focus (so a user
    /// on, say, VOX field stays on VOX but is now operating on the new
    /// slice).
    ///
    /// Auto-create on jump-to-uncreated-slice is deferred until the
    /// FlexLib NewSlice flow is wrapped to support targeting a specific
    /// index — current NewSlice() always creates the next available, not
    /// a particular target. For now, missing slices announce a polite
    /// "not yet created" message and the user can create via the Slice
    /// field's period key.
    /// </summary>
    private void JumpToSlice(int sliceIndex) => MoveToSlice(sliceIndex, null);

    /// <summary>
    /// The jump itself. <paramref name="thenSay"/> is asked once the move is
    /// made, and its words end the slice's own sentence: two announcements
    /// here would be one cutting the other (#1575). A refused jump never asks.
    /// </summary>
    private void MoveToSlice(int sliceIndex, Func<string>? thenSay)
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }

        int vfo = rig.SliceIndexToVFO(sliceIndex);
        if (vfo >= 0)
        {
            rig.RXVFO = vfo;
            EarconPlayer.ConfirmTone();
            // Announce the TRUE letter read back from the slice itself.
            string more = thenSay?.Invoke() ?? "";
            Radios.ScreenReaderOutput.Speak(
                SliceSentence.Active(rig) + (more.Length > 0 ? " " + more : ""), Radios.VerbosityLevel.Terse, true,
                subject: Radios.Speech.SpeechSubject.Split);
            return;
        }

        // We don't own a slice with this radio index. Letter arithmetic on a
        // RADIO index is identity-correct (index 3 is letter D whether or not
        // the slice exists), so it's safe for the miss messages. Three cases:
        //   - exceeds capacity:            not supported on this radio
        //   - exists, another client's:    in use by another station
        //   - within capacity, not there:  not yet created
        char letter = (char)('A' + sliceIndex);
        int totalCap = rig.TotalMaxSlices;
        if (sliceIndex >= totalCap)
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.slice.not_available_on_radio",
                    ("letter", letter), ("totalCap", totalCap)),
                Radios.VerbosityLevel.Critical, true);
        }
        else if (rig.SliceIndexOwnedByOther(sliceIndex))
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.slice.in_use_by_another", ("letter", letter)),
                Radios.VerbosityLevel.Critical, true);
        }
        else
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.slice.not_yet_created", ("letter", letter)),
                Radios.VerbosityLevel.Critical, true);
        }
    }

    // ────────────────────────────────────────────────────────────────
    //  The audio layer — Sprint 44 Track I, #514. Pan (Sprint 37 Track C,
    //  #304) and volume mode (Audio Arc Track A, 2026-08-11) were two
    //  modes: one on the value sub-layer engine, one hand-rolled beside
    //  it, which #305's closing note recorded as debt. They are ONE layer
    //  now, on the engine (Radios.ValueSubLayer), which owns every pattern
    //  decision — exits, cancel-restores, words-or-numbers under
    //  verbosity, the coalesced move speech. This class builds the
    //  definition, wires the earcons and routes keys.
    //
    //  Letters pick the target and Up/Down adjust everything; Left/Right
    //  ALSO adjust pan, because for that one target direction means
    //  something real. Plain H is help in every layer, so headphone wears
    //  Ctrl; plain P is PC output, so pan wears Ctrl too — the #515 rule
    //  for a letter already spoken for. Shift+letter jumps to a slice
    //  from inside the layer and pan follows; the layer never spends A-F
    //  on slices.
    //
    //  Sprint 44 Track N (#524) — Noel pressed it at the radio and called
    //  it thin, and everything he named already existed in FlexBase:
    //  slice volume (AudioGain — NOT the PC output volume; one is how loud
    //  the slice sits in the mix, the other how loud this computer plays),
    //  slice mute (SliceMute), PC audio on/off (PCAudio, until now only
    //  reachable as Ctrl+J, Ctrl+P, outside the layer whose P sets its
    //  level) and binaural receive (Binaural, whose control did not survive
    //  the WPF migration — it has one again since #537, on Home's audio
    //  expander and the Audio menu, speaking these same strings). The three
    //  switches are toggle targets — the Ctrl
    //  tier of #515, one press each, restored by Escape like everything
    //  else the layer moved.
    //
    //  THE LETTERS OF THE FOUR NEW TARGETS ARE PROVISIONAL. Noel has not
    //  ruled them (#524: "P for PC output is not intuitive", and four new
    //  targets make the whole set worse). Nothing that had a letter has
    //  moved; the new ones sit on keys that were free — V, Ctrl+M, Ctrl+A
    //  (the chord that WAS PC audio for months, #513), Ctrl+B — so they can
    //  be pressed tonight. The proposal for the whole map is in Track N's
    //  completion report; when it is ruled, the letters change here, in
    //  KeyInventory.AudioLayerCommands, in audio.json's pick_target_first
    //  and in the two help pages, and nowhere else.
    //
    //  Doors: Ctrl+J, V opens it with no target selected; Ctrl+J, Alt+P opens
    //  it with pan picked — the chords an operator's fingers know. The
    //  four-tier allocation (#515) gives the audio layer JJ key A; that
    //  letter, and what V becomes, are Track J's. EnterAudioLayer is the
    //  method to wire.
    // ────────────────────────────────────────────────────────────────

    private static string ProcessorSettingName(int setting) => setting switch
    {
        1 => Radios.Lexicon.Get("audio.processor.name_dx"),
        2 => Radios.Lexicon.Get("audio.processor.name_dx_plus"),
        _ => Radios.Lexicon.Get("audio.processor.name_normal"),
    };

    /// <summary>The door Ctrl+J, V opens. Kept under its old name so the
    /// leader switch is untouched; what it opens is the audio layer.</summary>
    private void EnterVolumeMode() => EnterAudioLayer(onPan: false);

    /// <summary>The door Ctrl+J, Alt+P opens: the audio layer with pan
    /// already picked, so "pan mode" is one keystroke shorter than it was
    /// rather than gone.</summary>
    private void EnterPanMode() => EnterAudioLayer(onPan: true);

    /// <summary>
    /// A switch target for a value sub-layer: on is Max, off is Min, the
    /// chord flips it and the pick is untouched (the Ctrl tier of #515, one
    /// press, restored by Escape like everything else the layer moved).
    /// Speech reads the shadow like every other target — except where the
    /// host can say the OUTCOME differs from the wish, which is what
    /// <paramref name="describe"/> is for. Shared by the audio layer and the
    /// noise layer (Sprint 48 Track F) so there is one builder of a switch,
    /// not one per layer; ValueLayerSelectKeyUniquenessTests reads these
    /// calls by name to hold each layer's chords unique.
    /// </summary>
    private static Radios.ValueTarget SwitchTarget(string id, Keys chord, Func<bool> read, Action<bool> apply,
        Func<bool, string> say, bool perSlice = false, Func<bool, string>? describe = null)
    {
        return new Radios.ValueTarget
        {
            Id = id,
            Name = "",
            ToggleKey = chord,
            PerSlice = perSlice,
            Read = () => read() ? 1 : 0,
            Apply = v => apply(v == 1),
            Min = 0,
            Max = 1,
            Step = 1,
            FineStep = 1,
            Axes = Radios.ValueLayerAxes.None,
            Number = v => say(v == 1),
            DescribeSelected = describe == null ? null : v => describe(v == 1),
        };
    }

    /// <summary>
    /// Enter the audio layer. Levels: slice volume (V, per slice), on-radio
    /// headphone (Ctrl+H), PC output (P), mic level (M), on-radio line out
    /// (L), compander level (C), speech processor mode (S), VOX gain (X),
    /// VOX delay (D), and pan (P, per slice). Switches, one press each: slice mute (Ctrl+M,
    /// per slice), PC audio on or off (Ctrl+P), binaural receive (Ctrl+B),
    /// the compander (Ctrl+C, beside its level on C) and the speech processor
    /// (Ctrl+S, beside its mode on S). The per-slice targets follow a Shift+letter jump. Up and
    /// Down adjust the picked level (Shift by one); Left and Right also
    /// adjust pan; Home, End and 0 place it at its minimum, maximum or
    /// centre (#522) — the engine's, on every target, so nothing here
    /// declares them. Enter keeps everything, Escape puts back everything
    /// that moved — switches included — out loud.
    /// </summary>
    internal void EnterAudioLayer(bool onPan)
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }

        string LetterNow() => rig.VFOToLetter(rig.RXVFO);

        // The PC output volume is app-level state, persisted by the main
        // window; it is written exactly once, on ANY exit, if it moved —
        // the volume-mode behaviour, now on the engine's exit hook.
        bool pcTouched = false;
        int centre = (FlexBase.MaxPan - FlexBase.MinPan) / 2;

        Radios.ValueTarget Level(string id, string nameKey, Keys select,
            Func<int> read, Action<int> apply, int min, int max, int step,
            string numberKey, string? selectedKey = null, Func<string>? note = null)
        {
            string name = Radios.Lexicon.Get(nameKey);
            return new Radios.ValueTarget
            {
                Id = id,
                Name = name,
                SelectKey = select,
                Read = read,
                Apply = apply,
                Min = min,
                Max = max,
                Step = step,
                FineStep = 1,
                TakesTypedNumber = true,
                Axes = Radios.ValueLayerAxes.UpDown,
                Number = v => Radios.Lexicon.Get(numberKey, ("value", v)),
                DescribeSelected = selectedKey == null
                    ? null
                    : v => Radios.Lexicon.Get(selectedKey, ("value", v)),
                Note = note,
                WrongAxisHint = () => Radios.Lexicon.Get("audio.audio_layer.uses_up_down", ("target", name)),
            };
        }

        // The switches below are built by SwitchTarget, shared with the noise
        // layer since Sprint 48 Track F so one idea has one builder.

        // Slice volume — how loud the slice you're on sits in the mix, 0 to
        // 100. NOT the PC output volume below: that is how loud this
        // computer plays, and conflating the two is why the layer felt
        // wrong (#524). Per slice, so a Shift+letter jump re-binds it and
        // the engine announces it again on the new slice.
        string sliceVolumeName = Radios.Lexicon.Get("audio.audio_layer.name_slice_volume");
        var sliceVolume = new Radios.ValueTarget
        {
            Id = "slice-volume",
            Name = sliceVolumeName,
            SelectKey = Keys.V,
            PerSlice = true,
            // By slice, as pan is: just after a jump the active slice is still
            // the old one, and its volume would be said for the new (#1575).
            Read = () => rig.ValidVFO(rig.RXVFO) ? rig.GetVFOGain(rig.RXVFO) : 0,
            Apply = v => rig.SetVFOGain(rig.RXVFO, v),
            Min = FlexBase.AudioGainMinValue,
            Max = FlexBase.AudioGainMaxValue,
            Step = 5,
            FineStep = 1,
            TakesTypedNumber = true,
            Axes = Radios.ValueLayerAxes.UpDown,
            Number = v => Radios.Lexicon.Get("audio.audio_layer.slice_volume", ("value", v)),
            DescribeSelected = v => rig.ValidVFO(rig.RXVFO)
                ? Radios.Lexicon.Get("audio.audio_layer.slice_volume_selected", ("letter", LetterNow()), ("value", v))
                : Radios.Lexicon.Get("audio.audio_layer.slice_volume_no_slice"),
            WrongAxisHint = () => Radios.Lexicon.Get("audio.audio_layer.uses_up_down", ("target", sliceVolumeName)),
        };

        var headphone = Level("headphone", "audio.audio_layer.name_headphone", Keys.H | Keys.Control,
            () => rig.HeadphoneGain, v => rig.HeadphoneGain = v, 0, 100, 5,
            "audio.audio_layer.headphone", "audio.audio_layer.headphone_selected");
        // #539 - O, not P. Noel's letter ruling of 2026-09-02 moved PC output to
        // O so that plain P could go back to pan. The pan half of that ruling
        // landed and this half did not, so BOTH targets carried Keys.P and
        // ValueSubLayer selects with FirstOrDefault - first registration wins,
        // and pcOutput is declared first. Pan was therefore unreachable by its
        // own letter while the layer's prompt string, both help pages and the
        // changelog all said O was PC output and P was pan. O did nothing at
        // all. Found by Track C reading the shipped key map rather than the
        // documentation.
        var pcOutput = Level("pc-output", "audio.audio_layer.name_pc_output", Keys.O,
            () => rig.PcOutputVolumeDb, v => { rig.PcOutputVolumeDb = v; pcTouched = true; },
            FlexBase.PcOutputVolumeDbMin, FlexBase.PcOutputVolumeDbMax, 1,
            "audio.audio_layer.pc_output");
        var mic = Level("mic", "audio.audio_layer.name_mic", Keys.M,
            () => rig.MicGain, v => rig.MicGain = v, FlexBase.MicGainMin, FlexBase.MicGainMax, 5,
            "audio.audio_layer.mic");
        var lineout = Level("lineout", "audio.audio_layer.name_lineout", Keys.L,
            () => rig.LineoutGain, v => rig.LineoutGain = v, 0, 100, 5,
            "audio.audio_layer.lineout", "audio.audio_layer.lineout_selected");
        var compander = Level("compander", "audio.audio_layer.name_compander", Keys.C,
            () => rig.CompanderLevel, v => rig.CompanderLevel = v,
            FlexBase.CompanderLevelMin, FlexBase.CompanderLevelMax, FlexBase.CompanderLevelIncrement,
            "audio.audio_layer.compander",
            note: () => rig.Compander == FlexBase.OffOnValues.on
                ? "" : Radios.Lexicon.Get("audio.audio_layer.compander_is_off_suffix"));

        // VOX gain and delay (#565) — the two numbers that make VOX work,
        // beside mic, compander and processor because they are the same
        // transmit chain. X for gain (V is slice volume), D for delay; both
        // letters were free, and Noel vetoes by ear. The FlexBase property
        // is the contract — two integers need no launcher. The note says
        // when the number is not in play: VOX off in a voice mode, or CW,
        // where rig.Vox reports break-in and these settings mean nothing,
        // so the off/on check is NOT asked there — it would answer about
        // break-in and call it VOX.
        string VoxNote()
        {
            string mode = rig.Mode?.ToUpperInvariant() ?? "";
            if (mode == "CW" || mode == "CWL" || mode == "CWU")
                return Radios.Lexicon.Get("audio.audio_layer.vox_not_in_cw_suffix");
            return rig.Vox == FlexBase.OffOnValues.on
                ? "" : Radios.Lexicon.Get("audio.audio_layer.vox_is_off_suffix");
        }
        var voxGain = Level("vox-gain", "audio.audio_layer.name_vox_gain", Keys.X,
            () => rig.VoxGain, v => rig.VoxGain = v,
            FlexBase.VoxGainMin, FlexBase.VoxGainMax, FlexBase.VoxGainIncrement,
            "audio.audio_layer.vox_gain", note: VoxNote);
        var voxDelay = Level("vox-delay", "audio.audio_layer.name_vox_delay", Keys.D,
            () => rig.VoxDelay, v => rig.VoxDelay = v,
            FlexBase.VoxDelayMin, FlexBase.VoxDelayMax, FlexBase.VoxDelayIncrement,
            "audio.audio_layer.vox_delay", note: VoxNote);
        // The radio moves in whole VoxDelayMS steps. Level's fine step of one
        // would speak a millisecond the radio rounds away; fine means one
        // radio step here, so every number spoken is one the radio can hold.
        voxDelay.FineStep = FlexBase.VoxDelayMS;
        voxDelay.TypedGrain = FlexBase.VoxDelayMS;

        // Up = stronger (Normal → DX → DX+), Down = gentler. Clamps at the
        // ends — wrapping on an arrow key is disorienting speech.
        string processorName = Radios.Lexicon.Get("audio.audio_layer.name_processor");
        var processor = new Radios.ValueTarget
        {
            Id = "processor",
            Name = processorName,
            SelectKey = Keys.S,
            Read = () => (int)rig.ProcessorSetting,
            Apply = v => rig.ProcessorSetting = (FlexBase.ProcessorSettings)v,
            Min = 0,
            Max = 2,
            Step = 1,
            FineStep = 1,
            Axes = Radios.ValueLayerAxes.UpDown,
            Number = v => Radios.Lexicon.Get("audio.audio_layer.processor", ("name", ProcessorSettingName(v))),
            Note = () => rig.ProcessorOn == FlexBase.OffOnValues.on
                ? "" : Radios.Lexicon.Get("audio.audio_layer.processor_is_off_suffix"),
            WrongAxisHint = () => Radios.Lexicon.Get("audio.audio_layer.uses_up_down", ("target", processorName)),
        };

        // Pan binds to whichever slice is active AT EACH PRESS, so a
        // Shift+letter jump inside the layer moves it to the new slice;
        // the engine re-seeds it after the jump (PerSlice). The number
        // form is the SAME string the Slice Operations field speaks for
        // its incremental pan — one vocabulary.
        var pan = new Radios.ValueTarget
        {
            Id = "pan",
            Name = "",
            SelectKey = Keys.P,
            PerSlice = true,
            Read = () => { int vfo = rig.RXVFO; return rig.ValidVFO(vfo) ? rig.GetVFOPan(vfo) : centre; },
            Apply = v => { int vfo = rig.RXVFO; if (rig.ValidVFO(vfo)) rig.SetVFOPan(vfo, v); },
            Min = FlexBase.MinPan,
            Max = FlexBase.MaxPan,
            Step = 5,
            FineStep = 1,
            TakesTypedNumber = true,
            Axes = Radios.ValueLayerAxes.Both,
            Anchor = centre,
            Number = v => Radios.Lexicon.Get("settings.pan.level", ("level", v)),
            // No Words. #536, ruled by Noel 2026-09-06: the number alone, at
            // every tier. Pan is 0-100 like slice volume, and neither says its
            // unit — a word after the figure buys nothing you cannot already
            // hear, and you hear this value on EVERY step of the control.
            DescribeSelected = v =>
            {
                int vfo = rig.RXVFO;
                if (!rig.ValidVFO(vfo)) return Radios.Lexicon.Get("audio.audio_layer.pan_no_slice");
                return Radios.Lexicon.Get("audio.audio_layer.pan_selected",
                    Radios.ScreenReaderOutput.CurrentVerbosity,
                    ("letter", rig.VFOToLetter(vfo)), ("level", v));
            },
        };

        // Mute — the SAME words the M key on any Home field says, so the two
        // doors into one fact say one sentence. Per slice, like pan.
        var mute = SwitchTarget("mute", Keys.M | Keys.Control,
            () => rig.ValidVFO(rig.RXVFO) && !rig.GetVFOAudio(rig.RXVFO),
            on =>
            {
                rig.SetVFOAudio(rig.RXVFO, !on);
                ToggleFeedback.LayerTone(on);
            },
            on => Radios.Lexicon.Get(on ? "audio.mute.slice_muted" : "audio.mute.slice_unmuted", ("letter", LetterNow())),
            perSlice: true);

        // PC audio on or off — the switch beside the level, closing #524's
        // seam (a layer that sets how loud PC audio plays but cannot turn it
        // on). The state change and its tone live in PCAudioToggle
        // (globals.vb), the road the JJ key Ctrl+P and the menu take; it is
        // asked for only when the wanted state differs, so a restore that
        // lands on the current state is silent. Turning it on can FAIL (no
        // usable sound device), so the answer reads the OUTCOME off the rig
        // rather than the wish — PCAudioHandler's rule, kept here.
        var pcAudio = SwitchTarget("pc-audio", Keys.P | Keys.Control,
            () => rig.PCAudio,
            on => { if (rig.PCAudio != on) _context.PCAudioToggle(); },
            on => Radios.Lexicon.Get(on ? "audio.pc_audio.on" : "audio.pc_audio.off"),
            describe: wanted => rig.PCAudio ? Radios.Lexicon.Get("audio.pc_audio.on")
                : wanted ? Radios.Lexicon.Get("audio.pc_audio.could_not_start")
                : Radios.Lexicon.Get("audio.pc_audio.off"));

        // The compander and the speech processor, on or off — each beside the
        // level or mode it already had in here (C and S). Sprint 48 Track F,
        // under Noel's ruling of 2026-10-05 (#518): the audio layer holds the
        // switch for anything whose level it already holds, and the top-level
        // copies (plain C, Shift+P) are gone. Ctrl+C is copy at the TOP level
        // by the Windows convention (#433); inside a layer that only ever
        // holds levels and switches there is nothing to copy, and Ctrl+letter
        // flipping the switch whose level is on the letter is this layer's own
        // rule (#514, ruling two). THESE TWO CHORDS ARE PROVISIONAL, like every
        // letter in here (#524): Noel vetoes by ear. The words are the ones the
        // top-level toggles said — "{label} on", "{label} off" — with the
        // layer's own names for the two, so one subject keeps one name.
        var companderSwitch = SwitchTarget("compander-switch", Keys.C | Keys.Control,
            () => rig.Compander == FlexBase.OffOnValues.on,
            on =>
            {
                rig.Compander = on ? FlexBase.OffOnValues.on : FlexBase.OffOnValues.off;
                ToggleFeedback.LayerTone(on);
            },
            on => Radios.Lexicon.Get(on ? "audio.dsp.toggled_on" : "audio.dsp.toggled_off",
                ("label", Radios.Lexicon.Get("audio.audio_layer.name_compander"))));
        var processorSwitch = SwitchTarget("processor-switch", Keys.S | Keys.Control,
            () => rig.ProcessorOn == FlexBase.OffOnValues.on,
            on =>
            {
                rig.ProcessorOn = on ? FlexBase.OffOnValues.on : FlexBase.OffOnValues.off;
                ToggleFeedback.LayerTone(on);
            },
            on => Radios.Lexicon.Get(on ? "audio.dsp.toggled_on" : "audio.dsp.toggled_off",
                ("label", Radios.Lexicon.Get("audio.audio_layer.name_processor"))));

        // Binaural receive — radio-wide, a toggle with no level beside it.
        var binaural = SwitchTarget("binaural", Keys.B | Keys.Control,
            () => rig.Binaural == FlexBase.OffOnValues.on,
            on =>
            {
                rig.Binaural = on ? FlexBase.OffOnValues.on : FlexBase.OffOnValues.off;
                ToggleFeedback.LayerTone(on);
            },
            on => Radios.Lexicon.Get(on ? "audio.binaural.on" : "audio.binaural.off"));

        var targets = new List<Radios.ValueTarget>
        {
            sliceVolume, headphone, pcOutput, mic, lineout, compander, processor, voxGain, voxDelay, pan,
            mute, pcAudio, binaural, companderSwitch, processorSwitch,
        };

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "audio",
            Selection = Radios.ValueLayerSelection.ByLetter,
            Targets = targets,
            InitialTarget = onPan ? targets.IndexOf(pan) : -1,
            // Entry says where you are and what is picked, and stops: H
            // does the rest (#519, #524). Track P owns how this scales with
            // verbosity; the strings are short at every tier on purpose.
            DescribeLayerEntry = layer => layer.CurrentTarget == pan
                ? Radios.Lexicon.Get("audio.audio_layer.entered_on_pan",
                    Radios.ScreenReaderOutput.CurrentVerbosity, ("target", layer.DescribeTarget(pan)))
                : Radios.Lexicon.Get("audio.audio_layer.entered", Radios.ScreenReaderOutput.CurrentVerbosity),
            // The spoken fallback, reached only by a host with no surface
            // (#200's knob): Track K's sentence, count first, from the same
            // rows the list shows. The keyboard never gets here — H opens
            // the list through ListCommands below.
            DescribeLayerHelp = layer => KeyLayerHelp.SpokenList(KeyInventory.AudioLayerContext),
            DescribeClosed = () => Radios.Lexicon.Get("audio.audio_layer.closed"),
            // #536, ruled by Noel 2026-09-06: say that everything went back,
            // not what each thing went back TO. Escape means abandon, and the
            // operator is returning to the state they were in when they opened
            // the layer — a state they already know. Reciting three values on
            // the way out spends speech telling them where they just came from.
            //
            // This also deletes the per-item rendering, which had grown two
            // renderers for one list: pan had its own lexicon string while every
            // other target went through FormOf, and the casing had drifted
            // between them ("Headphone 40, PC volume 12 dB, pan 40").
            DescribeLayerRestored = (layer, restored) => Radios.Lexicon.Get(
                restored.Count == 0
                    ? "audio.audio_layer.restored_nothing"
                    : "audio.audio_layer.restored"),
            PickTargetHint = () => Radios.Lexicon.Get("audio.audio_layer.pick_target_first"),
            // #778: the keys that act with the layer still open — the
            // verbosity cycle, push to talk and the transmit lock.
            // Everything else the layer does not bind is refused, Alt chords,
            // F1 and the brackets included; the only ways out are Enter,
            // Escape and the JJ key.
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            HostKeys = LayerSliceJump,
            // #547: a letter that means nothing out there and sits one
            // modifier from a chord in here is a slip, and the layer says so
            // rather than vanishing. Reaching for Ctrl+B and getting B was
            // the report.
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.AudioLayerContext, key),
            // #778: a key the layer does not take stays, and this is what it
            // hears when it is no near miss and a target is already picked;
            // a typed number also hears the fine step where that is true.
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.AudioLayerContext, key, why),
            DescribeFineStep = LayerFineStep,
            ListCommands = () => TryShowLayerCommandList(KeyInventory.AudioLayerContext),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.AudioLayerContext),
            Exited = why => { if (pcTouched) _context.GetMainWindow()?.PersistPcOutputVolume(); },
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                // #528: below Chatty a refused key is the thunk alone, so the
                // engine must know whether the thunk will be heard.
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        OpenValueLayer(def);
    }

    // ────────────────────────────────────────────────────────────────
    //  The filter layer — Sprint 44 Track I, #516. JJ key F once Track J
    //  wires the door; EnterFilterLayer is the method to wire.
    //
    //  The modifier picks the TARGET and the key picks the VERB: Left
    //  Shift is the low edge, Right Shift the high edge, no modifier the
    //  whole filter. Left and Right walk the addressed target; Up and Down
    //  slide the whole filter; Ctrl+Up and Ctrl+Down widen and narrow it
    //  about its centre; S speaks the addressed target; T and R switch
    //  between the transmit filter (radio-wide) and the receive filter
    //  (per slice, where the layer lands). The edges step explicitly and
    //  never accelerate — an edge is placed by number, and the ear will not
    //  say when 2,700 hertz has been reached.
    //
    //  The four targets on each side are COORDINATES on one low/high pair
    //  the host holds (FilterBank), so they are Linked: the engine re-reads
    //  each before stepping, and Escape restores through one snapshot of
    //  both pairs rather than coordinate by coordinate. The receive rails
    //  and step are the bracket chords' own (FreqOutHandlers), so the two
    //  doors into the same filter step by one rule; the transmit rails are
    //  the radio's (TXFilterLowMax = TXFilterHigh - 50), and a rail is said
    //  out loud because a control that silently refuses to move is
    //  indistinguishable from a broken one.
    //
    //  The bracket chords and the edge grab work in here too, as this
    //  layer's own keys (FilterLayerBrackets; Noel, 2026-10-21 06:37: the
    //  brackets move a filter in no other layer). Not built:
    //  transmit presets — FilterPresets is driven from the slice's receive
    //  filter and has nothing to offer the transmit side (reported, not
    //  invented).
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// One side's low/high pair as the layer holds it — the shadow the
    /// four coordinate targets read and write, and the entry pair Escape
    /// puts back. Seeded from the radio once, at entry (and again for the
    /// receive side after a slice jump), then stepped locally.
    /// </summary>

    /// <summary>Everything one side (receive or transmit) contributes.</summary>
    private sealed class FilterSide
    {
        public string Group = "";
        public string IdPrefix = "";
        public bool PerSlice;
        // The newest request, and completions adopted only when they answer it
        // (Radios.FilterRequestBank, round eight): an older completion can no
        // longer roll a held key back.
        public Radios.FilterRequestBank Bank = new Radios.FilterRequestBank();
        public Func<int> LowMin = () => 0;
        public Func<int> HighMax = () => 0;
        public int MinWidth = 50;
        public Func<int> StepNow = () => 50;
        public Action<int, int> Apply = (l, h) => { };
        /// <summary>
        /// Optional: write a pair and say the result once the write has run,
        /// from the edges it produced (#747 round six). Null keeps the engine's
        /// own readout of the requested edges, which is right only where the
        /// layer's rails are the radio's own (the transmit side).
        /// </summary>
        public Action<int, int, Func<int, int, string>, Action<string>>? ApplyThenSay;
        public Func<int, string> LowEdge = v => v.ToString();
        public Func<int, string> HighEdge = v => v.ToString();
        public Func<string> Range = () => "";
        public Func<string> Width = () => "";
        /// <summary>
        /// The range and width readouts of GIVEN edges (round eight): a write's
        /// completion describes the edges IT produced, never the bank, which may
        /// already hold a newer request.
        /// </summary>
        public Func<int, int, string> RangeAt = (l, h) => "";
        public Func<int, int, string> WidthAt = (l, h) => "";
        public Func<string> Report = () => "";
    }

    private FilterSide? _filterRx;

    /// <summary>
    /// The noise layer's own answer to a slice jump, while it is open: the
    /// controller re-reads its Escape picture on the new slice (Sprint 49
    /// Track E repair round 1, B1), so leaving a slice confirms that slice's
    /// work, as <see cref="LayerSliceJump"/> promises for every layer.
    /// </summary>
    private Action<int>? _noiseSliceJumped;

    private static int ClampSafe(int value, int min, int max)
        => max < min ? min : Math.Clamp(value, min, max);

    private static string AtLimit(string what)
        => Radios.Lexicon.Get("audio.filter_layer.at_limit", ("what", what));

    /// <summary>
    /// The edges a width would land on about the current centre, kept
    /// inside the side's bounds and never narrower than its minimum.
    /// </summary>
    /// <remarks>
    /// A width that will not fit about the centre SLIDES into the bounds
    /// before it is truncated, so a filter widened against a band edge grows
    /// on the side that still has room — which is what "wider" means to the
    /// hand that asked. It used to truncate: the edge that hit the bound
    /// stopped and the other one kept its half, so widening near a bound
    /// gained half of what was asked, and Ctrl+End (#522) reported the
    /// maximum while landing well short of it — the engine's Constrain and
    /// the host's Apply computed two different answers from one number.
    /// </remarks>
    private static (int low, int high) EdgesForWidth(FilterSide s, int width)
    {
        int centre = (s.Bank.Low + s.Bank.High) / 2;
        int half = width / 2;
        int low = centre - half;
        int high = centre + (width - half);
        int lowMin = s.LowMin(), highMax = s.HighMax();
        if (low < lowMin) { high += lowMin - low; low = lowMin; }
        if (high > highMax) { low -= high - highMax; high = highMax; }
        if (low < lowMin) low = lowMin;
        if (high - low < s.MinWidth)
        {
            high = low + s.MinWidth;
            if (high > highMax) { high = highMax; low = high - s.MinWidth; }
        }
        return (low, high);
    }

    /// <summary>The four coordinates of one side: low edge, high edge, whole, width.</summary>
    private static IEnumerable<Radios.ValueTarget> FilterTargetsFor(FilterSide s)
    {
        const int outer = 24000;
        yield return new Radios.ValueTarget
        {
            Id = s.IdPrefix + "-low",
            Group = s.Group,
            PerSlice = s.PerSlice,
            Linked = true,
            Axes = Radios.ValueLayerAxes.LeftRight,
            Shift = Radios.ShiftSide.Left,
            TakesTypedNumber = true,
            Min = -outer,
            Max = outer,
            StepNow = s.StepNow,
            Read = () => s.Bank.Low,
            Constrain = v => ClampSafe(v, s.LowMin(), s.Bank.High - s.MinWidth),
            Apply = v => s.Apply(v, s.Bank.High),
            ApplyThenSay = s.ApplyThenSay == null ? null : (v, say) => s.ApplyThenSay(v, s.Bank.High, (l, _) => s.LowEdge(l), say),
            Number = s.LowEdge,
            DescribeSelected = s.LowEdge,
            DescribeRail = v => AtLimit(s.LowEdge(v)),
        };
        yield return new Radios.ValueTarget
        {
            Id = s.IdPrefix + "-high",
            Group = s.Group,
            PerSlice = s.PerSlice,
            Linked = true,
            Axes = Radios.ValueLayerAxes.LeftRight,
            Shift = Radios.ShiftSide.Right,
            TakesTypedNumber = true,
            Min = -outer,
            Max = outer,
            StepNow = s.StepNow,
            Read = () => s.Bank.High,
            Constrain = v => ClampSafe(v, s.Bank.Low + s.MinWidth, s.HighMax()),
            Apply = v => s.Apply(s.Bank.Low, v),
            ApplyThenSay = s.ApplyThenSay == null ? null : (v, say) => s.ApplyThenSay(s.Bank.Low, v, (_, h) => s.HighEdge(h), say),
            Number = s.HighEdge,
            DescribeSelected = s.HighEdge,
            DescribeRail = v => AtLimit(s.HighEdge(v)),
        };
        // The whole filter, positioned by its low edge with the width
        // carried along. Left/Right and Up/Down both slide it — no
        // modifier means the whole filter, whichever pair the hand is on.
        yield return new Radios.ValueTarget
        {
            Id = s.IdPrefix + "-filter",
            Group = s.Group,
            PerSlice = s.PerSlice,
            Linked = true,
            Axes = Radios.ValueLayerAxes.Both,
            Shift = Radios.ShiftSide.None,
            Min = -outer,
            Max = outer,
            StepNow = s.StepNow,
            Read = () => s.Bank.Low,
            Constrain = v => ClampSafe(v, s.LowMin(), s.HighMax() - s.Bank.Width),
            Apply = v => s.Apply(v, v + s.Bank.Width),
            ApplyThenSay = s.ApplyThenSay == null ? null : (v, say) => s.ApplyThenSay(v, v + s.Bank.Width, s.RangeAt, say),
            Number = _ => s.Range(),
            DescribeSelected = _ => s.Report(),
            DescribeRail = _ => AtLimit(s.Range()),
        };
        // Width about the centre: one step on each side per press.
        yield return new Radios.ValueTarget
        {
            Id = s.IdPrefix + "-width",
            Group = s.Group,
            PerSlice = s.PerSlice,
            Linked = true,
            Axes = Radios.ValueLayerAxes.UpDown,
            Ctrl = true,
            TakesTypedNumber = true,
            Min = s.MinWidth,
            Max = outer,
            StepNow = () => 2 * s.StepNow(),
            Read = () => s.Bank.Width,
            Constrain = v => { var (l, h) = EdgesForWidth(s, v); return h - l; },
            Apply = v => { var (l, h) = EdgesForWidth(s, v); s.Apply(l, h); },
            ApplyThenSay = s.ApplyThenSay == null ? null : (v, say) => { var (l, h) = EdgesForWidth(s, v); s.ApplyThenSay(l, h, s.WidthAt, say); },
            Number = _ => s.Width(),
            DescribeSelected = _ => s.Width(),
            DescribeRail = _ => AtLimit(s.Width()),
        };
    }

    /// <summary>
    /// Write a transmit pair through the two radio setters. They queue in
    /// order and FlexLib clamps each edge against the OTHER edge's current
    /// value, so the edge that opens the gap goes first; an edge that has
    /// not moved is not written.
    /// </summary>
    private static void ApplyTxFilter(Radios.FlexBase rig, Radios.FilterRequestBank tx, int low, int high)
    {
        bool lowMoves = low != tx.Low, highMoves = high != tx.High;
        if (low < tx.Low)
        {
            if (lowMoves) rig.TXFilterLow = low;
            if (highMoves) rig.TXFilterHigh = high;
        }
        else
        {
            if (highMoves) rig.TXFilterHigh = high;
            if (lowMoves) rig.TXFilterLow = low;
        }
        tx.Set(low, high);
    }

    /// <summary>
    /// The filter report — low, high and width — in the one wording both
    /// the layer and the Ctrl+J readouts use, so two doors into the same
    /// fact say the same sentence. The width is a filter readout's width
    /// from the shared formatter (#747): "2.75 k" at Terse, "width 2750
    /// hertz" at Chatty (Noel, 2026-11-06, J15).
    /// </summary>
    private static string FilterReport(string key, int low, int high)
        => Radios.Lexicon.Get(key, ("low", low), ("high", high),
            ("width", Radios.HertzSpeech.ReadoutWidth(high - low, Radios.HertzUnitStyle.KiloLetter)));

    /// <summary>
    /// Enter the filter layer on the active slice's receive filter. See the
    /// region comment for the grammar.
    /// </summary>
    internal void EnterFilterLayer()
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }
        if (!rig.ValidVFO(rig.RXVFO))
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("audio.filter_layer.no_slice"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        // Everything on the receive side is by slice, as pan is: just after a
        // jump the active slice is still the old one (#1575).
        string RxMode() => rig.ReceiveSliceMode ?? rig.Mode;
        var rx = new FilterSide
        {
            Group = "receive",
            IdPrefix = "rx",
            PerSlice = true,
            LowMin = () => FreqOutHandlers.FilterBoundsForMode(RxMode()).lowMin,
            HighMax = () => FreqOutHandlers.FilterBoundsForMode(RxMode()).highMax,
            MinWidth = FreqOutHandlers.MinFilterWidthHz,
        };
        rx.StepNow = () => FreqOutHandlers.GetAdaptiveFilterStep(rx.Bank.Low, rx.Bank.High);
        rx.Apply = (l, h) => { rx.Bank.Set(l, h); rig.SetVFOFilter(rig.RXVFO, l, h); };
        // A move is said once FlexLib has run the write, from the edges it
        // produced (#747 round six): in FM it changes nothing, and in RTTY
        // and the other modes it may stop short of the layer's own rails. The
        // bank takes the request at once, so a held key keeps stepping, and
        // the result when it lands.
        rx.ApplyThenSay = (l, h, readout, say) =>
        {
            long ticket = rx.Bank.Request(l, h);
            rig.SetVFOFilter(rig.RXVFO, l, h, applied =>
            {
                // Adopted only if no newer press has asked for something since.
                rx.Bank.Complete(ticket, applied.Low, applied.High);
                say(Radios.FilterReadouts.Said(applied, readout,
                    (low, high) => AtLimit(Radios.Lexicon.Get("audio.filter.range", ("low", low), ("high", high))),
                    Radios.ScreenReaderOutput.CurrentVerbosity));
            });
        };
        rx.LowEdge = v => Radios.Lexicon.Get("audio.filter.low_edge", ("low", v));
        rx.HighEdge = v => Radios.Lexicon.Get("audio.filter.high_edge", ("high", v));
        rx.RangeAt = (lo, hi) => Radios.Lexicon.Get("audio.filter.range", ("low", lo), ("high", hi));
        rx.Range = () => { var (lo, hi) = rx.Bank.Pair; return rx.RangeAt(lo, hi); };
        // The width through the shared formatter, as the layer's own report
        // says it (#747, integration pass finding 10). Terse leads with the
        // width ("Width 2.75 k, 100 to 2850"); Chatty is the ruled readout,
        // "RX filter 100 to 2850, width 2750 hertz" (J15).
        rx.WidthAt = (lo, hi) => Radios.Lexicon.Get("audio.filter_layer.width", Radios.ScreenReaderOutput.CurrentVerbosity,
            ("width", Radios.HertzSpeech.ReadoutWidth(hi - lo, Radios.HertzUnitStyle.KiloLetter)), ("low", lo), ("high", hi));
        rx.Width = () => { var (lo, hi) = rx.Bank.Pair; return rx.WidthAt(lo, hi); };
        rx.Report = () => FilterReport("audio.filter.rx_report", rx.Bank.Low, rx.Bank.High);

        var tx = new FilterSide
        {
            Group = "transmit",
            IdPrefix = "tx",
            PerSlice = false,
            LowMin = () => rig.TXFilterLowMin,
            HighMax = () => rig.TXFilterHighMax,
            // The radio's own minimum transmit width, which is what
            // TXFilterLowMax and TXFilterHighMin are computed against. It is
            // a RAIL, not a step: since #527 the transmit edges walk by the
            // width-adaptive ladder the receive edges use, so pressing T no
            // longer changes what an arrow is worth.
            MinWidth = rig.TXFilterLowIncrement,
        };
        tx.StepNow = () => FreqOutHandlers.GetAdaptiveFilterStep(tx.Bank.Low, tx.Bank.High);
        tx.Apply = (l, h) => ApplyTxFilter(rig, tx.Bank, l, h);
        // As the receive side: a move is said once FlexLib has run the write,
        // from what it set (#747 round seven).
        tx.ApplyThenSay = (l, h, readout, say) =>
        {
            long ticket = tx.Bank.Request(l, h);
            rig.SetTXFilter(l, h, applied =>
            {
                tx.Bank.Complete(ticket, applied.Low, applied.High);
                say(Radios.FilterReadouts.Tx(applied, readout, Radios.ScreenReaderOutput.CurrentVerbosity));
            });
        };
        tx.LowEdge = v => Radios.Lexicon.Get("audio.tx.filter_low", ("value", v));
        tx.HighEdge = v => Radios.Lexicon.Get("audio.tx.filter_high", ("value", v));
        tx.RangeAt = (lo, hi) => Radios.Lexicon.Get("audio.tx_filter.range", ("low", lo), ("high", hi));
        tx.Range = () => { var (lo, hi) = tx.Bank.Pair; return tx.RangeAt(lo, hi); };
        tx.WidthAt = (lo, hi) => Radios.Lexicon.Get("audio.filter_layer.tx_width", Radios.ScreenReaderOutput.CurrentVerbosity,
            ("width", Radios.HertzSpeech.ReadoutWidth(hi - lo, Radios.HertzUnitStyle.KiloLetter)), ("low", lo), ("high", hi));
        tx.Width = () => { var (lo, hi) = tx.Bank.Pair; return tx.WidthAt(lo, hi); };
        tx.Report = () => FilterReport("audio.filter.tx_report", tx.Bank.Low, tx.Bank.High);

        _filterRx = rx;
        var targets = FilterTargetsFor(rx).Concat(FilterTargetsFor(tx)).ToList();
        var brackets = new FilterLayerBrackets(targets, direction => StepFilterPreset(rig, rx.Bank, direction));
        Func<Keys, bool> bracketKeys = k => _valueLayer != null && brackets.Handle(_valueLayer, k);

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "filter",
            Selection = Radios.ValueLayerSelection.ByModifier,
            Targets = targets,
            GroupKeys = new Dictionary<Keys, string> { [Keys.R] = "receive", [Keys.T] = "transmit" },
            InitialGroup = "receive",
            DescribeGroup = g => g == "transmit" ? tx.Report() : rx.Report(),
            SpeakKey = Keys.S,
            ShiftSideNow = () => _heldShift ?? PhysicalKeys.ShiftSideNow(),
            // Seeded from the radio ONCE, here, at entry; the restore puts
            // back only the side that moved.
            Snapshot = () =>
            {
                var (low, high) = rig.GetVFOFilter(rig.RXVFO);
                rx.Bank.Seed(low, high);
                tx.Bank.Seed(rig.TXFilterLow, rig.TXFilterHigh);
                return () =>
                {
                    if (rx.Bank.Touched) rig.SetVFOFilter(rig.RXVFO, rx.Bank.EntryLow, rx.Bank.EntryHigh);
                    if (tx.Bank.Touched) ApplyTxFilter(rig, tx.Bank, tx.Bank.EntryLow, tx.Bank.EntryHigh);
                };
            },
            DescribeLayerEntry = layer => Radios.Lexicon.Get("audio.filter_layer.entered",
                Radios.ScreenReaderOutput.CurrentVerbosity, ("filter", rx.Report())),
            // The spoken fallback for a host with no surface (#200); the
            // keyboard's H opens Track K's list through ListCommands.
            DescribeLayerHelp = layer => KeyLayerHelp.SpokenList(KeyInventory.FilterLayerContext),
            DescribeClosed = () => Radios.Lexicon.Get("audio.filter_layer.closed"),
            // #536: the same summary the audio layer gives. The edges are read
            // back from the banks rather than from `restored`, because a filter
            // edge is a pair and the layer's restore list counts targets — so
            // "touched" is the honest test of whether anything moved here.
            DescribeLayerRestored = (layer, restored) => Radios.Lexicon.Get(
                (rx.Bank.Touched || tx.Bank.Touched)
                    ? "audio.filter_layer.restored"
                    : "audio.filter_layer.restored_nothing"),
            WhichShiftHint = () => Radios.Lexicon.Get("audio.filter_layer.which_shift"),
            NoVerbHint = () => Radios.Lexicon.Get("audio.filter_layer.no_verb"),
            WrongAxisHint = () => Radios.Lexicon.Get("audio.filter_layer.no_verb"),
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            HostKeys = k => LayerSliceJump(k) || bracketKeys(k),
            AltKeys = bracketKeys,
            LetGoFirst = brackets.LetGoOfEdge,
            // #547, the same rule as the audio layer. This layer's letters are
            // S, T and R, so a Ctrl+S or a Shift+T recovers here instead of
            // ending the mode without a word.
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.FilterLayerContext, key),
            // #778: nothing is ever "picked" in a ByModifier layer, so this is
            // the answer for every refused key here that is not a near miss.
            // The fine step is wired like the other layers' and the engine
            // never says it here: Shift chooses an edge in this layer.
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.FilterLayerContext, key, why),
            DescribeFineStep = LayerFineStep,
            ListCommands = () => TryShowLayerCommandList(KeyInventory.FilterLayerContext),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.FilterLayerContext),
            Exited = why => { _filterRx = null; },
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                // #528: below Chatty a refused key is the thunk alone, so the
                // engine must know whether the thunk will be heard.
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        OpenValueLayer(def);
    }

    private readonly Radios.PresetCycleCursor _layerPresets = new();

    /// <summary>
    /// Alt with a bracket in the filter layer: the previous or next receive
    /// preset, by the operator's own list, as Home does it. The layer's pair
    /// takes the edges the preset produced, so the next key steps from there
    /// and Escape puts the preset back with everything else.
    /// </summary>
    private void StepFilterPreset(Radios.FlexBase rig, Radios.FilterRequestBank bank, int direction)
    {
        void Say(string text) => Radios.ScreenReaderOutput.Speak(text, Radios.VerbosityLevel.Terse, true);
        var presets = TuningHandlers?.FilterPresets;
        if (presets == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.filter.no_presets"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }
        var (low, high) = bank.Pair;
        long ticket = bank.Request(low, high);
        _layerPresets.Cycle(rig, presets, rig.ReceiveSliceMode ?? rig.Mode ?? "USB", direction,
            (said, applied) => { bank.Complete(ticket, applied.Low, applied.High); Say(said); },
            widest => Say(Radios.Lexicon.Get(widest ? "settings.filter.preset_widest" : "settings.filter.preset_narrowest")),
            rig.RXVFO);
    }

    // ────────────────────────────────────────────────────────────────
    //  The noise layer — JJ key N (ruled by Noel 2026-10-05; "no second
    //  door" 2026-10-10). Built in Sprint 48 Track F (#518) as ten switches;
    //  REBUILT in Sprint 49 Track E as the noise surface's layer, on the
    //  ruled letter list (2026-11-07, questions 1 and 7, "accepted, I like
    //  it"; Shift+Alt for the rest, 21:07 to 21:08).
    //
    //  THIS METHOD IS WIRING ONLY. Every key's meaning is in NoiseLayerKeys
    //  and every rule — the replace rule, levers, favourites, the brackets,
    //  defaults, presets, the 0 key, what is said — is in NoiseController,
    //  which the Audio menu and the Home expander call too. So a key and its
    //  menu row say the same sentence because there is one place that says
    //  it (E4), not because somebody kept two copies in step.
    //
    //  The four tiers: a plain letter is a radio engine; Ctrl and a letter a
    //  computer engine; Shift and a letter jumps to a slice (LayerSliceJump,
    //  every layer's); Shift with Alt is the rest. No plain Alt chord is
    //  taken: they are refused here as in every other layer, except Alt+F4.
    //
    //  ESCAPE PUTS EVERYTHING BACK through the definition's Snapshot: every
    //  switch, lever, preset applied and favourite changed since the layer
    //  opened, written back only where it differs. Listen to what was removed
    //  is cleared on every way out.
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Enter the noise layer. See the region comment: the keys are
    /// <see cref="NoiseLayerKeys"/>, the rules are <see cref="NoiseController"/>.
    /// </summary>
    internal void EnterNoiseLayer() => EnterNoiseLayer(_context.GetMainWindow()?.Noise);

    /// <summary>
    /// Enter the noise layer over a given controller: the app's one
    /// (<c>MainWindow.Noise</c>) from the overload above, or, in a windowless
    /// test, one over fakes, because the main window cannot be built on the
    /// live desk (Sprint 49 Track E repair round 1, B2's route test).
    /// </summary>
    internal void EnterNoiseLayer(NoiseController? noise)
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }
        if (noise == null) { LeaderNoRadio(); return; }

        noise.BeginSession();
        _noiseSliceJumped = noise.NoteActiveSlice;
        var keys = new NoiseLayerKeys(noise, ToggleFeedback.LayerTone);
        bool restoredSomething = false;

        // THE GATED THREE, DECLARED ONCE: the radio's advanced reducers. H's
        // closing sentence reads these, and only these.
        var gatedSwitches = new[]
        {
            (Key: "R", Capability: Radios.RadioCapability.NoiseReductionNeural),
            (Key: "S", Capability: Radios.RadioCapability.NoiseReductionSpectral),
            (Key: "F", Capability: Radios.RadioCapability.NoiseReductionFilter),
        };

        // The engine needs one target to stand on; every key the layer has is
        // the host's (HostKeys runs before the engine's own arrows, Home, End
        // and 0), so this one is never picked, never toggled, never named.
        var placeholder = new Radios.ValueTarget
        {
            Id = "noise",
            Name = Radios.Lexicon.Get("audio.noise_layer.name"),
            Read = () => 0,
            Apply = _ => { },
            Number = _ => "",
        };

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "noise",
            Selection = Radios.ValueLayerSelection.ByLetter,
            Targets = new List<Radios.ValueTarget> { placeholder },
            InitialTarget = -1,
            DescribeLayerEntry = layer => Radios.Lexicon.Get("audio.noise_layer.entered",
                Radios.ScreenReaderOutput.CurrentVerbosity),
            // H lists the keys this radio can actually use, and names the gated
            // ones together in one closing sentence - ruled by Noel 2026-10-17
            // over marking each gated row in place. The keys stay bound,
            // pressable and self-explaining; only where they are named changes.
            //
            // ONE gating answer for both of H's surfaces (#741): the spoken
            // form here, and the list window ListCommands opens below. The
            // window used to be built from the ungated rows, so on this
            // layer, which is always long enough to take the window, the
            // lift was unreachable.
            DescribeLayerHelp = layer =>
            {
                var gating = NoiseGating();
                return gating == null
                    ? KeyLayerHelp.SpokenList(KeyInventory.NoiseLayerContext)
                    : KeyLayerHelp.SpokenList(KeyInventory.NoiseLayerContext, gating.UnavailableKeys, gating.ClosingSentence);
            },
            DescribeClosed = () => Radios.Lexicon.Get("audio.noise_layer.closed"),
            Snapshot = () =>
            {
                var snap = noise.TakeSnapshot();
                return () => restoredSomething = noise.RestoreSnapshot(snap, "noise layer escape");
            },
            // A transmit part put back while keyed waits for the unkey, and the
            // closing sentence says so (Track H2 repair round 1, item 4).
            // And it says what was put back and what was kept (repair 1, F4):
            // a change made elsewhere while the layer was open stays (#1150).
            DescribeLayerRestored = (layer, restored) => noise.WithRestoreTiming(Radios.Lexicon.Get(
                noise.RestoreClosingKey(restoredSomething))),
            // In the layer's direction (words round): after T the radio letters do nothing.
            // With an engine chosen there is nothing to choose, so an unknown
            // key gets the ordinary "not a key" line (#1553).
            PickTargetHint = () => keys.SomethingChosen ? "" : Radios.Lexicon.Get(noise.SwitchesOnlyKey),
            WrongAxisHint = () => Radios.Lexicon.Get(noise.SwitchesOnlyKey),
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            // A held key saves a default once: its repeats would clear it and save it again.
            HostKeys = k => LayerSliceJump(k)
                || (k == NoiseLayerKeys.SaveDefaultKey && _context.GetMainWindow()?.RegistryKeyIsRepeat == true)
                || keys.Handle(k),
            AltKeys = keys.HandleShiftAlt,
            StatedNameNow = keys.StatedName,
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.NoiseLayerContext, key),
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.NoiseLayerContext, key, why),
            TypedNumber = keys.TypedNumber,
            DescribeFineStep = LayerFineStep,
            ListCommands = () => TryShowLayerCommandList(KeyInventory.NoiseLayerContext, NoiseGating),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.NoiseLayerContext),
            // Listen to what was removed is never left on, the 0 key's
            // "back" belongs to this session only, and the Escape picture
            // stops collecting this layer's writes.
            Exited = why => { _noiseSliceJumped = null; noise.ClearListening(); noise.EndLayerSession(); noise.EndSnapshot(); },
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                // #528: below Chatty a refused key is the thunk alone, so the
                // engine must know whether the thunk will be heard.
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        // H lists the keys this radio can actually use, and names the gated
        // ones together in one closing sentence - ruled by Noel 2026-10-17
        // over marking each gated row in place. The keys stay bound,
        // pressable and self-explaining; only where they are named changes.
        // Null when nothing is shut.
        KeyLayerHelp.LayerGating? NoiseGating()
        {
            var gate = NoiseLayerGateOverride;
            bool IsClosed(Radios.RadioCapability c) =>
                gate != null ? gate(c) != Radios.CapabilityBlock.None : rig.CapabilityIsClosedOnThisRadio(c);
            Radios.CapabilityBlock Why(Radios.RadioCapability c) =>
                gate != null ? gate(c) : rig.CapabilityClosedReason(c);

            var closed = gatedSwitches.Where(g => IsClosed(g.Capability)).ToList();
            if (closed.Count == 0) return null;

            // Hardware and subscription are different sentences, and the
            // honest one depends on why. If a radio somehow has both
            // reasons across the three, hardware wins: it is the permanent
            // fact, and telling somebody about a subscription for a feature
            // their radio cannot run is the actively harmful error.
            bool anyHardware = closed.Any(g => Why(g.Capability) == Radios.CapabilityBlock.Hardware);

            string sentence = Radios.Lexicon.Get(
                anyHardware
                    ? "audio.noise_layer.gated_keys_unavailable"
                    : GatedKeysLicenceKeyPendingNoel(closed
                        .Select(g => rig.CapabilityLicenceReasonCode(g.Capability))
                        .Where(code => code != null)
                        .Distinct(StringComparer.Ordinal)
                        .ToList()),
                ("keys", KeyLayerHelp.SpeakKeyList(closed.Select(g => g.Key).ToList())));

            return new KeyLayerHelp.LayerGating(
                closed.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase),
                sentence);
        }

        // PLACEHOLDER #720/#752. One layer summary may cover several refused
        // features, hence the list. Every reason combination preserves today's
        // key until Noel supplies the reviewed tier-aware variants.
        static string GatedKeysLicenceKeyPendingNoel(IReadOnlyList<string?> reasonCodes)
        {
            // PLACEHOLDER #720 for one or mixed plus, ea, license_file,
            // built_in and unknown reasons.
            _ = reasonCodes;
            return "audio.noise_layer.gated_keys_unsubscribed";
        }

        OpenValueLayer(def);
    }

    // ────────────────────────────────────────────────────────────────
    //  The tuning layer, JJ key T (#518; #1429 step 7, design 9.3; the
    //  contents ruled by Noel 2026-12-16 17:32, Q5, and Escape's rule by
    //  Q16, taken as recommended)
    //
    //  Ctrl and Shift with Up and Down tune by the coarse and fine step,
    //  whatever is picked: the same chords as everywhere, through
    //  FreqOutHandlers.TuneByStep, so they speak as tuning speaks in the
    //  window. C picks the coarse step and F the fine one; plain Up and Down
    //  then walk the picked step along the operator's own list (WalkStep, the
    //  walk the Tuning Steps keys use), and Home and End go to its ends. S
    //  speaks the frequency and both steps; K rounds to the nearest kilohertz,
    //  the Frequency field's own K; Ctrl+D switches tuning speech debounce,
    //  moved here from the top-level D.
    //
    //  THE ONE PATH, NOT A SECOND ONE. Every key here that changes something
    //  calls the code the window's own keys call. The engine holds only which
    //  step is picked and the debounce switch; the step pickers' plain arrows
    //  and Home and End are host keys, so the step speech, the list's ends and
    //  the coalescing stay WalkStep's.
    //
    //  ESCAPE PUTS BACK what the layer changed: the frequency the slice was on
    //  when the layer opened (or when a Shift+letter jump reached it), both
    //  steps and the debounce switch. Enter keeps them (Q16: no exception for
    //  this layer). The keys inside are the design's proposals; #518 says the
    //  letters are Noel's to walk.
    // ────────────────────────────────────────────────────────────────

    /// <summary>The tuning keys' handlers, from the main window.</summary>
    private FreqOutHandlers? TuningHandlers => _context.GetMainWindow()?.FreqHandlers;

    /// <summary>
    /// Switch tuning speech debounce and keep the choice: the setting the
    /// Tuning page shows, saved at once as the top-level D saved it.
    /// </summary>
    private void SetTuneDebounce(AudioOutputConfig config, bool on)
    {
        config.TuneDebounceEnabled = on;
        var configDir = _context.GetConfigDirectory();
        if (configDir != null && !AudioOutputConfig.UpdateSaved(configDir, c => c.TuneDebounceEnabled = on, config))
            AudioOutputConfig.SayChoiceNotSaved();
    }

    /// <summary>
    /// Enter the tuning layer. See the region comment for its keys and why
    /// each is the window's own code.
    /// </summary>
    internal void EnterTuningLayer()
    {
        var rig = _context.GetRigControl();
        var tuning = TuningHandlers;
        if (rig == null || tuning == null) { LeaderNoRadio(); return; }
        var config = _context.GetMainWindow()?.CurrentAudioConfig;

        string StepNow(bool coarse) => Radios.Lexicon.Get(
            coarse ? "settings.tuning.coarse_step_now" : "settings.tuning.fine_step_now",
            ("step", FreqOutHandlers.FormatStepForSpeech(coarse ? tuning.CoarseTuneStep : tuning.FineTuneStep)));

        // A picker: the engine holds that it is picked and says its step; the
        // host keys below do the walking.
        Radios.ValueTarget StepPicker(string id, Keys select, bool coarse) => new Radios.ValueTarget
        {
            Id = id,
            Name = "",
            SelectKey = select,
            Read = () => 0,
            Apply = _ => { },
            Min = 0,
            Max = 0,
            Step = 1,
            FineStep = 1,
            Number = _ => StepNow(coarse),
            WrongAxisHint = () => Radios.Lexicon.Get("settings.tuning_layer.up_down_only"),
        };
        var coarseStep = StepPicker("coarse-step", Keys.C, coarse: true);
        var fineStep = StepPicker("fine-step", Keys.F, coarse: false);

        // Today's words for the switch (the lexicon's own on and off), and the
        // top-level D's refusal when no audio configuration is loaded.
        string Debounce(bool on) => Radios.Lexicon.Get(on ? "settings.tune_debounce.on" : "settings.tune_debounce.off");
        var debounce = SwitchTarget("debounce", Keys.D | Keys.Control,
            () => config?.TuneDebounceEnabled == true,
            on =>
            {
                if (config == null) return;
                SetTuneDebounce(config, on);
                ToggleFeedback.LayerTone(on);
            },
            Debounce,
            describe: on =>
            {
                if (config != null) return Debounce(on);
                EarconPlayer.LeaderInvalidTone();
                return Radios.Lexicon.Get("settings.tune_debounce.no_audio_config");
            });

        // What Escape puts back (repair 3 of the steps 6 to 8 repair round):
        // the layer's own tunes of the shown frequency, on the slice it opened
        // on, answered by the radio; and both steps and the switch. A
        // Shift+letter jump keeps what was done on the old slice (the audio
        // layer's rule) and starts again on the new one.
        var frequency = new LayerFrequencyUndo(rig, tuning, FlexBase.TuneTarget.Shown);
        // This visit, once entered (repair round 2, repair 3): a late answer to
        // its Escape never says the layer closed while a newer visit is open.
        Radios.ValueSubLayer? visit = null;
        int startCoarse = tuning.CoarseTuneStep, startFine = tuning.FineTuneStep;
        bool? startDebounce = config?.TuneDebounceEnabled;
        bool othersPutBack = false;
        var back = LayerFrequencyUndo.Back.Unchanged;

        string Escaped(LayerFrequencyUndo.Back what) => LayerEscapeWords(what,
            "settings.tuning_layer.closed", "settings.tuning_layer.restored", "settings.tuning_layer.restored_nothing",
            othersPutBack ? "settings.tuning_layer.steps_restored" : null);

        Action Restore() => () =>
        {
            othersPutBack = false;
            if (tuning.CoarseTuneStep != startCoarse || tuning.FineTuneStep != startFine)
            {
                tuning.ApplyStepSizes(startCoarse, startFine, speak: false);
                othersPutBack = true;
            }
            if (config != null && startDebounce is bool d && config.TuneDebounceEnabled != d)
            {
                SetTuneDebounce(config, d);
                othersPutBack = true;
            }
            var answers = new LayerEscapeAnswers();   // this put-back's own answers (repair round 3, repair 2)
            back = frequency.PutBack(later => SayLayerEscapeLater("tuning", visit, answers, later, Escaped));
        };

        bool TuningKeys(Keys k) => frequency.Key(() => TuningKey(k));

        bool TuningKey(Keys k)
        {
            if (LayerSliceJump(k))
            {
                frequency.AfterSliceJump();
                return true;
            }
            switch (k)
            {
                case Keys.Up | Keys.Control: tuning.TuneByStep(true, +1); return true;
                case Keys.Down | Keys.Control: tuning.TuneByStep(true, -1); return true;
                case Keys.Up | Keys.Shift: tuning.TuneByStep(false, +1); return true;
                case Keys.Down | Keys.Shift: tuning.TuneByStep(false, -1); return true;
                case Keys.S:
                    {
                        string subject = Radios.Speech.SpeechSubject.ValueLayer("tuning", "speak");
                        Radios.ScreenReaderOutput.Speak(tuning.DescribeFrequencyAndSteps(),
                            Radios.Speech.SpeechIntent.Latest, Radios.VerbosityLevel.Terse,
                            coalesceKey: subject, kind: Radios.Speech.SpeechCoalesceKind.Query,
                            subject: subject);
                        return true;
                    }
                case Keys.K: tuning.RoundToKilohertzAndSay(); return true;
            }

            var picked = _valueLayer?.CurrentTarget;
            if (picked != coarseStep && picked != fineStep) return false;
            bool coarse = picked == coarseStep;
            switch (k)
            {
                case Keys.Up: tuning.WalkStep(coarse, +1); return true;
                case Keys.Down: tuning.WalkStep(coarse, -1); return true;
                case Keys.Home: tuning.StepToEnd(coarse, largest: false); return true;
                case Keys.End: tuning.StepToEnd(coarse, largest: true); return true;
            }
            return false;
        }

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "tuning",
            Selection = Radios.ValueLayerSelection.ByLetter,
            Targets = new List<Radios.ValueTarget> { coarseStep, fineStep, debounce },
            InitialTarget = -1,
            // Entry says where you are and stops, as the noise layer does; H
            // does the rest.
            DescribeLayerEntry = layer => Radios.Lexicon.Get("settings.tuning_layer.entered"),
            DescribeLayerHelp = layer => KeyLayerHelp.SpokenList(KeyInventory.TuningLayerContext),
            DescribeClosed = () => Radios.Lexicon.Get("settings.tuning_layer.closed"),
            DescribeLayerRestored = (layer, restored) => Escaped(back),
            PickTargetHint = () => Radios.Lexicon.Get("settings.tuning_layer.pick_step"),
            WrongAxisHint = () => Radios.Lexicon.Get("settings.tuning_layer.up_down_only"),
            Snapshot = Restore,
            // Ctrl+F, the frequency box, from inside this layer (Noel
            // 2026-12-20 21:53: "ctrl+f can go into tuning for sure ... ctrl+f
            // doesn't work the same way in any other layer"). The layer closes
            // as Enter closes it, keeping the tuning so far with no put-back,
            // and DoCommand then opens the box itself, as the JJ key's Ctrl+F
            // does, so the box never opens over a live layer. Whatever chord
            // the registry binds to the box today, so a remap is honoured,
            // read without the mode filter so it is the same key in every
            // host the layer opens in (repair 3, below).
            ConfirmThenActKeys = IsFrequencyBoxChord,
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            HostKeys = TuningKeys,
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.TuningLayerContext, key),
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.TuningLayerContext, key, why),
            // No fine-step sentence after a typed number: Shift with the
            // arrows TUNES in this layer, it is not the picked value's fine step.
            ListCommands = () => TryShowLayerCommandList(KeyInventory.TuningLayerContext),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.TuningLayerContext),
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        visit = OpenValueLayer(def);
        _layerVisits["tuning"] = visit;
    }

    // ────────────────────────────────────────────────────────────────
    //  The band layer, JJ key B (#1429 step 7, design 9.4; ruled by Noel
    //  2026-12-16 17:32, Q5)
    //
    //  Opens with the bands picked: plain Up and Down go to the next higher
    //  and lower band (BandNavigate, with band memory and the arrival
    //  sentence), Home and End to 160 and 6 metres. The named bands are the
    //  window's own keys: F3 to F9 for 160, 80, 40, 20, 15, 10 and 6 metres,
    //  Shift+F3 to Shift+F6 for 60, 30, 17 and 12. C picks the 60 metre
    //  channels, and plain Up and Down then step them as Alt+Shift+Up and
    //  Down do in the window; B picks the bands again. S speaks the band and
    //  the frequency. Escape goes back to the frequency the slice was on when
    //  the layer opened (or when a Shift+letter jump reached it); Enter keeps.
    //
    //  Like the tuning layer, every key that moves anything calls the
    //  window's own code, and the engine holds only what is picked. The keys
    //  inside are the design's proposals; B for "the bands again" is this
    //  build's, because C needs a way back.
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The band the window's function keys name, inside the band layer: the
    /// same chords the registry binds by default (F3 to F9, Shift+F3 to
    /// Shift+F6). Null for any other key.
    /// </summary>
    internal static HamBands.Bands.BandNames? BandLayerFunctionKey(Keys k) => k switch
    {
        Keys.F3 => HamBands.Bands.BandNames.m160,
        Keys.F4 => HamBands.Bands.BandNames.m80,
        Keys.F5 => HamBands.Bands.BandNames.m40,
        Keys.F6 => HamBands.Bands.BandNames.m20,
        Keys.F7 => HamBands.Bands.BandNames.m15,
        Keys.F8 => HamBands.Bands.BandNames.m10,
        Keys.F9 => HamBands.Bands.BandNames.m6,
        Keys.F3 | Keys.Shift => HamBands.Bands.BandNames.m60,
        Keys.F4 | Keys.Shift => HamBands.Bands.BandNames.m30,
        Keys.F5 | Keys.Shift => HamBands.Bands.BandNames.m17,
        Keys.F6 | Keys.Shift => HamBands.Bands.BandNames.m12,
        _ => null,
    };

    /// <summary>
    /// Enter the band layer. See the region comment for its keys.
    /// </summary>
    internal void EnterBandLayer()
    {
        var rig = _context.GetRigControl();
        var win = _context.GetMainWindow();
        var tuning = win?.FreqHandlers;
        if (rig == null || win == null || tuning == null) { LeaderNoRadio(); return; }

        // A picker: the engine holds which one is picked; the host keys below
        // do the stepping.
        Radios.ValueTarget BandPicker(string id, Keys select, string sayKey) => new Radios.ValueTarget
        {
            Id = id,
            Name = "",
            SelectKey = select,
            Read = () => 0,
            Apply = _ => { },
            Min = 0,
            Max = 0,
            Step = 1,
            FineStep = 1,
            Number = _ => Radios.Lexicon.Get(sayKey),
            WrongAxisHint = () => Radios.Lexicon.Get("settings.band_layer.up_down_only"),
        };
        var bands = BandPicker("bands", Keys.B, "settings.band_layer.bands_picked");
        var channels = BandPicker("channels", Keys.C, "settings.band_layer.channels_picked");

        // What Escape puts back (repair 3 of the steps 6 to 8 repair round):
        // the layer's own moves, on the slice it opened on, answered by the
        // radio. A Shift+letter jump keeps what was done on the old slice and
        // starts again on the new one.
        //
        // Every key here moves the RECEIVE slice (repair 4): the 60 metre
        // channel steps always have (SixtyMeterChannelNavigate writes the
        // receive frequency, as Alt+Shift+Up and Down do in the window), and
        // the Band field, which shows the receive band, tunes the receive
        // slice since repair 1. So the band steps, the ends, the named bands,
        // S and what Escape reads and writes back all name the receive slice
        // too, and a split with the transmit frequency showing cannot step one
        // slice and put back the other.
        const FlexBase.TuneTarget onSlice = FlexBase.TuneTarget.Receive;
        var frequency = new LayerFrequencyUndo(rig, tuning, onSlice);
        Radios.ValueSubLayer? visit = null;   // this visit, once entered (repair round 2, repair 3)
        var back = LayerFrequencyUndo.Back.Unchanged;

        string Escaped(LayerFrequencyUndo.Back what) => LayerEscapeWords(what,
            "settings.band_layer.closed", "settings.band_layer.restored", "settings.band_layer.restored_nothing", null);

        Action Restore() => () =>
        {
            var answers = new LayerEscapeAnswers();   // this put-back's own answers (repair round 3, repair 2)
            back = frequency.PutBack(later => SayLayerEscapeLater("band", visit, answers, later, Escaped));
        };

        bool BandKeys(Keys k) => frequency.Key(() => BandKey(k));

        bool BandKey(Keys k)
        {
            if (LayerSliceJump(k))
            {
                frequency.AfterSliceJump();
                return true;
            }
            if (BandLayerFunctionKey(k) is HamBands.Bands.BandNames named)
            {
                if (!win.RegistryKeyIsRepeat) tuning.BandJump(named, onSlice);
                return true;
            }
            if (k == Keys.S)
            {
                string subject = Radios.Speech.SpeechSubject.ValueLayer("band", "speak");
                Radios.ScreenReaderOutput.Speak(tuning.DescribeBandAndFrequency(onSlice),
                    Radios.Speech.SpeechIntent.Latest, Radios.VerbosityLevel.Terse,
                    coalesceKey: subject, kind: Radios.Speech.SpeechCoalesceKind.Query,
                    subject: subject);
                return true;
            }

            var picked = _valueLayer?.CurrentTarget;
            // One press, one band (#1542): a held key does nothing, as in
            // Home's Band field (ScreenFieldsPanel.BandFieldKey says what a
            // reader's down and up pairs do).
            if (win.RegistryKeyIsRepeat && (k is Keys.Home or Keys.End
                || (k is Keys.Up or Keys.Down && picked == bands)))
                return true;

            // Home and End are the band ends whatever is picked (the steps 6
            // to 8 repair round, repair 6, a builder's choice): with the 60
            // metre channels picked they pick the bands again, as B would,
            // and jump, so Up and Down afterwards step bands from the end
            // reached rather than a channel back on 60 metres.
            if (k is Keys.Home or Keys.End)
            {
                if (picked != bands) _valueLayer?.Select(bands);
                tuning.BandToEnd(highest: k == Keys.End, onSlice);
                return true;
            }
            if (picked == bands)
            {
                switch (k)
                {
                    case Keys.Up: tuning.BandNavigate(+1, onSlice); return true;
                    case Keys.Down: tuning.BandNavigate(-1, onSlice); return true;
                }
            }
            else if (picked == channels)
            {
                switch (k)
                {
                    case Keys.Up: win.SixtyMeterChannelNavigate(+1); return true;
                    case Keys.Down: win.SixtyMeterChannelNavigate(-1); return true;
                }
            }
            return false;
        }

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "band",
            Selection = Radios.ValueLayerSelection.ByLetter,
            Targets = new List<Radios.ValueTarget> { bands, channels },
            // Opens with the bands picked (design 9.4).
            InitialTarget = 0,
            DescribeLayerEntry = layer => Radios.Lexicon.Get("settings.band_layer.entered"),
            DescribeLayerHelp = layer => KeyLayerHelp.SpokenList(KeyInventory.BandLayerContext),
            DescribeClosed = () => Radios.Lexicon.Get("settings.band_layer.closed"),
            DescribeLayerRestored = (layer, restored) => Escaped(back),
            PickTargetHint = () => Radios.Lexicon.Get("settings.band_layer.pick_hint"),
            WrongAxisHint = () => Radios.Lexicon.Get("settings.band_layer.up_down_only"),
            Snapshot = Restore,
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            HostKeys = BandKeys,
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.BandLayerContext, key),
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.BandLayerContext, key, why),
            // No fine-step sentence after a typed number: nothing here has one.
            ListCommands = () => TryShowLayerCommandList(KeyInventory.BandLayerContext),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.BandLayerContext),
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        visit = OpenValueLayer(def);
        _layerVisits["band"] = visit;
    }

    // ────────────────────────────────────────────────────────────────
    //  The mode layer (JJ key M, #518) — the keys are ModeLayerKeys'
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Enter the mode layer: a letter asks for its mode and the layer stays
    /// open until Enter, Escape or the JJ key (Noel, 2026-12-27 11:37).
    /// </summary>
    internal void EnterModeLayer()
    {
        var rig = _context.GetRigControl();
        var win = _context.GetMainWindow();
        if (rig == null || win == null) { LeaderNoRadio(); return; }

        var keys = new ModeLayerKeys(rig, win);
        bool putBack = false;

        // Nothing here has a level, so the engine's one target is never picked
        // and every key is the host's, as in the noise layer.
        var placeholder = new Radios.ValueTarget
        {
            Id = "mode",
            Name = "",
            Read = () => 0,
            Apply = _ => { },
            Number = _ => "",
        };

        var def = new Radios.ValueSubLayerDefinition
        {
            Id = "mode",
            Selection = Radios.ValueLayerSelection.ByLetter,
            Targets = new List<Radios.ValueTarget> { placeholder },
            InitialTarget = -1,
            DescribeLayerEntry = layer => Radios.Lexicon.Get("settings.mode_layer.entered"),
            DescribeLayerHelp = layer => KeyLayerHelp.SpokenList(KeyInventory.ModeLayerContext),
            DescribeClosed = () => Radios.Lexicon.Get("settings.mode_layer.closed"),
            Snapshot = () => () => putBack = keys.PutBack(),
            DescribeLayerRestored = (layer, restored) => keys.RestoreRefusal is { } why
                ? Radios.Lexicon.Get("settings.mode_layer.not_restored", ("reason", why))
                : Radios.Lexicon.Get(
                    putBack ? "settings.mode_layer.restored"
                    : keys.Changed ? "settings.mode_layer.closed"
                    : "settings.mode_layer.restored_nothing"),
            // An arrow, Home, End or a digit has nothing to move here.
            PickTargetHint = () => LayerUnknownKey(KeyInventory.ModeLayerContext, Keys.None, Radios.ValueLayerRefusal.NowhereToGo),
            PassThroughKeys = ActsInPlaceInsideALayer,
            DescribeUnavailableHere = LayerKeyUnavailableHere,
            // Shift+D is a mode here, so the mode keys come before the slice jump.
            HostKeys = k =>
            {
                if (keys.Handle(k)) return true;
                if (LayerSliceJump(k)) { keys.StartHere(); return true; }
                return false;
            },
            AltKeys = keys.HandleAlt,
            MeansSomethingOutside = MeansSomethingOutsideTheLayer,
            DescribeNearMiss = key => LayerNearMiss(KeyInventory.ModeLayerContext, key),
            DescribeUnknownKey = (key, why) => LayerUnknownKey(KeyInventory.ModeLayerContext, key, why),
            ListCommands = () => TryShowLayerCommandList(KeyInventory.ModeLayerContext),
            OpenExplorer = () => TryOpenLayerExplorer(KeyInventory.ModeLayerContext),
            Cues = new Radios.ValueLayerCues
            {
                Entered = EarconPlayer.LeaderEnterTone,
                Closed = EarconPlayer.LeaderCancelTone,
                Invalid = EarconPlayer.LeaderInvalidTone,
                Help = EarconPlayer.LeaderHelpTone,
                Audible = () => EarconPlayer.IsOn(EarconPlayer.EarconCategory.CommandsAndConfirmations),
            },
        };

        OpenValueLayer(def);
    }

    /// <summary>
    /// What a tuning or band layer's Escape says, by what became of the
    /// frequency (#1429, the steps 6 to 8 repair round, repair 3). Restored
    /// only on the radio's acknowledgement; nothing at all while the answer is
    /// awaited (the close tone has sounded, and the answer says the rest); a
    /// step or switch restore never stands in for the frequency's. DRAFT words
    /// for the new outcomes.
    /// </summary>
    /// <param name="back">What became of the frequency.</param>
    /// <param name="closedKey">The layer's "closed" sentence.</param>
    /// <param name="restoredKey">Everything the layer changed is back.</param>
    /// <param name="nothingKey">The layer changed nothing.</param>
    /// <param name="othersKey">Said first when the layer put back something
    /// besides the frequency (the tuning layer's steps and switch), or null.</param>
    internal static string LayerEscapeWords(LayerFrequencyUndo.Back back, string closedKey,
        string restoredKey, string nothingKey, string? othersKey)
    {
        string closed = Radios.Lexicon.Get(closedKey);
        string WithOthers(string sentence) =>
            othersKey == null ? sentence : Radios.Lexicon.Get(othersKey) + " " + sentence;
        switch (back)
        {
            case LayerFrequencyUndo.Back.Unchanged:
                return Radios.Lexicon.Get(othersKey == null ? nothingKey : restoredKey);
            case LayerFrequencyUndo.Back.Accepted:
                return Radios.Lexicon.Get(restoredKey);
            case LayerFrequencyUndo.Back.Waiting:
            case LayerFrequencyUndo.Back.Stale:
                return "";
            case LayerFrequencyUndo.Back.TargetChanged:
                return WithOthers(Radios.Lexicon.Get("settings.layer_restore.target_changed", ("closed", closed)));
            case LayerFrequencyUndo.Back.MovedElsewhere:
                return WithOthers(Radios.Lexicon.Get("settings.layer_restore.moved_elsewhere", ("closed", closed)));
            case LayerFrequencyUndo.Back.NoAnswerYet:
                return WithOthers(Radios.Lexicon.Get("settings.layer_restore.no_answer", ("closed", closed)));
            default:
                EarconPlayer.LeaderInvalidTone();
                return WithOthers(Radios.Lexicon.Get("settings.layer_restore.refused", ("closed", closed)));
        }
    }

    /// <summary>
    /// What an earlier visit's late Escape answer says while a newer visit of
    /// the same layer is open (#1429, the steps 6 to 8 repair round 2, repair
    /// 3): what became of the frequency, never that the layer closed. An
    /// acknowledgement says nothing when it is back as the Escape intended,
    /// unless that put-back already said it had no answer: then the success
    /// ends the uncertainty the operator heard (repair round 3, repair 2).
    /// DRAFT: the existing refusal and no-answer sentences with the closing
    /// part left empty, and settings.layer_restore.back_after_no_answer.
    /// </summary>
    /// <param name="back">What became of the frequency.</param>
    /// <param name="noAnswerSaid">Whether this put-back already said "No answer from the radio yet".</param>
    internal static string LayerEscapeWordsForAnEarlierVisit(LayerFrequencyUndo.Back back, bool noAnswerSaid)
    {
        switch (back)
        {
            case LayerFrequencyUndo.Back.Accepted:
                return noAnswerSaid ? Radios.Lexicon.Get("settings.layer_restore.back_after_no_answer") : "";
            case LayerFrequencyUndo.Back.Refused:
                EarconPlayer.LeaderInvalidTone();
                return Radios.Lexicon.Get("settings.layer_restore.refused", ("closed", "")).TrimEnd();
            case LayerFrequencyUndo.Back.NoAnswerYet:
                return Radios.Lexicon.Get("settings.layer_restore.no_answer", ("closed", "")).TrimEnd();
            default:
                return "";
        }
    }

    /// <summary>
    /// What one layer Escape's put-back has said so far (repair round 3,
    /// repair 2). Read and written on the window's thread only.
    /// </summary>
    private sealed class LayerEscapeAnswers
    {
        /// <summary>"No answer from the radio yet" was said for this put-back.</summary>
        public bool NoAnswerSaid;
    }

    /// <summary>
    /// The visit of each JJ key layer entered last, by the layer's id (repair
    /// round 2, repair 3): the tuning and band layers note theirs.
    /// </summary>
    private readonly Dictionary<string, Radios.ValueSubLayer> _layerVisits = new();

    /// <summary>
    /// Whether a visit of <paramref name="layerId"/> other than
    /// <paramref name="visit"/> is the live layer now.
    /// </summary>
    internal bool NewerVisitOpen(string layerId, Radios.ValueSubLayer? visit)
    {
        var live = _valueLayer;
        return live != null && live.IsLive && !ReferenceEquals(live, visit)
            && _layerVisits.TryGetValue(layerId, out var latest) && ReferenceEquals(latest, live);
    }

    /// <summary>
    /// A layer's Escape, answered by the radio after the layer closed: said
    /// on the layer's status subject, as Escape itself is. On the window's
    /// thread. While a newer visit of the same layer is open, the earlier
    /// visit's answer never says the layer closed (repair round 2, repair 3),
    /// and a success after this put-back said it had no answer is still said
    /// (repair round 3, repair 2).
    /// </summary>
    private void SayLayerEscapeLater(string layerId, Radios.ValueSubLayer? visit, LayerEscapeAnswers answers,
        LayerFrequencyUndo.Back back, Func<LayerFrequencyUndo.Back, string> escaped)
    {
        bool newer = NewerVisitOpen(layerId, visit);
        string text = newer ? LayerEscapeWordsForAnEarlierVisit(back, answers.NoAnswerSaid) : escaped(back);
        if (back == LayerFrequencyUndo.Back.NoAnswerYet && !string.IsNullOrEmpty(text)) answers.NoAnswerSaid = true;
        if (newer)
            JJTrace.Tracing.TraceLine("SayLayerEscapeLater(" + layerId + "): an earlier visit's " + back
                + " while a newer visit is open; said without the closing", System.Diagnostics.TraceLevel.Info);
        if (string.IsNullOrEmpty(text)) return;
        // The foreground has just gone back to another program (#749): this
        // waits for the reader to land there, as the closing sentence does.
        if (JustGaveBack)
        {
            OnceTheReaderHasLanded(() => SayLayerClosing(text, layerId));
            return;
        }
        Radios.ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Terse,
            subject: Radios.Speech.SpeechSubject.ValueLayerStatus(layerId));
    }

    // ────────────────────────────────────────────────────────────────
    //  Hooks every layer shares
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The universal slice jump from inside a layer (#515): Shift+A through
    /// Shift+H jump to that slice and the layer stays live. Per-slice
    /// targets re-bind to the new slice, and what the operator is working on
    /// (the value picked, or the filter layer's receive filter) is said on the
    /// end of the slice's own sentence. What was done on the old slice is kept, not restored: the
    /// operator confirmed it by leaving. The transmit filter is radio-wide,
    /// so on that side the jump changes the slice and nothing else. The
    /// noise layer, whose one target is a placeholder, keeps the rule through
    /// its controller: the radio part of its Escape picture is read again on
    /// the new slice, with nothing touched (repair round 1, B1).
    /// </summary>
    private bool LayerSliceJump(Keys k)
    {
        if ((k & Keys.Modifiers) != Keys.Shift) return false;
        Keys code = k & Keys.KeyCode;
        if (code < Keys.A || code > Keys.H) return false;

        var rig = _context.GetRigControl();
        int before = rig?.RXVFO ?? -1;
        bool Moved() => rig != null && rig.RXVFO != before && _valueLayer != null;
        MoveToSlice(code - Keys.A, () => Moved() ? LayerOnItsNewSlice(rig!) : "");
        if (Moved()) _noiseSliceJumped?.Invoke(rig!.RXVFO);
        return true;
    }

    /// <summary>
    /// The live layer takes up the slice just jumped to and gives back what it
    /// has there, unsaid. Everything is read by slice: the radio command that
    /// makes this slice the active one is still in the queue (#1575).
    /// </summary>
    private string LayerOnItsNewSlice(FlexBase rig)
    {
        if (_filterRx == null) return _valueLayer!.RebindUnsaid(t => t.PerSlice);
        var (low, high) = rig.GetVFOFilter(rig.RXVFO);
        _filterRx.Bank.Seed(low, high);
        _valueLayer!.RebindUnsaid(t => t.PerSlice);
        return _valueLayer.CurrentGroup == "receive" ? _valueLayer.SwitchGroupUnsaid("receive") : "";
    }

    /// <summary>
    /// H inside a layer: this layer's keys as Track K's surface presents
    /// them (#519) — the count first, spoken when the layer is short, a
    /// navigable list when it is long. Both layers are long.
    /// </summary>
    /// <remarks>
    /// Until Sprint 44 Track N this returned false, and the engine fell back
    /// to <c>KeyInventory.LayerHelpSpeech</c>: 1,100 characters as ONE
    /// utterance, about ninety seconds of speech with no way back — a second
    /// implementation of the idea <see cref="KeyLayerHelp"/> had already
    /// built, in a disjoint file, merged with zero conflict (#524). That
    /// duplicate is deleted; this is the one door. Marshalled onto the main
    /// window's dispatcher the way <see cref="LeaderKeyHelp"/> is, because a
    /// layer key can arrive from a dialog's handler. The list owns the
    /// keyboard while it is up (<see cref="KeyHelpSurfaces"/>) and the layer
    /// is still live when it closes; the engine has already played the help
    /// cue by the time this runs.
    /// </remarks>
    private bool TryShowLayerCommandList(string context, Func<KeyLayerHelp.LayerGating?>? gating = null)
    {
        // The gating is read here, at the press, so the window and the
        // spoken form answer from the same moment (#741). A layer with no
        // gated keys passes none and gets exactly the list it always had.
        var lifted = gating?.Invoke();
        _context.Trace("Layer help list: " + context
            + (lifted == null ? "" : " (" + lifted.UnavailableKeys.Count + " key(s) lifted as unavailable)"));
        var layer = _valueLayer;
        OnMainDispatcher(() =>
        {
            KeyLayerHelp.Present(context, lifted, layer == null ? null : new LayerListHost(this, layer, context));
            SayLayerStillActive(layer, context);
        });
        return true;
    }

    /// <summary>
    /// The live layer behind its key list (#158): a key pressed there goes to
    /// the layer's own handler, by the road a key pressed in the layer takes.
    /// </summary>
    private sealed class LayerListHost : ILayerListHost
    {
        private readonly KeyCommands _owner;
        private readonly Radios.ValueSubLayer _layer;
        private readonly string _context;

        internal LayerListHost(KeyCommands owner, Radios.ValueSubLayer layer, string context)
        {
            _owner = owner;
            _layer = layer;
            _context = context;
        }

        public bool IsLive => ReferenceEquals(_owner._valueLayer, _layer) && _layer.IsLive;

        // An Alt chord is the layer's only where the layer binds it (the noise
        // layer's Shift+Alt keys); the rest are the window's, whose buttons
        // are Alt+C and Alt+X.
        public bool StopTune(Keys chord) => IsLive && _owner.StopLayerTune(chord);

        public bool Press(Keys chord, bool isRepeat) => IsLive
            && _owner.WithKeyRepeat(isRepeat, () => (chord & Keys.Alt) != 0
                ? _owner.NamingThePress(chord, () =>
                    _owner.DoValueLayerKey(chord, firstRefusalOnly: true) != Radios.ValueLayerKeyResult.PassThrough)
                : _owner.DoCommand(chord, fromDialog: true));

        public string? StatedName(Keys chord, string name) => IsLive ? _layer.StatedName(chord, name) : null;

        public bool IsTypingANumber => IsLive && _layer.IsTypingANumber;
        public void DropTypedNumber() => _layer.DropTypedNumber();

        public void OpenExplorer() => _owner.TryOpenLayerExplorer(_context);
    }

    /// <summary>
    /// How long after a help surface closes the layer says it is still active:
    /// long enough for the window to have gone and the reader to have started
    /// on where focus landed, so this queues behind it.
    /// </summary>
    private static readonly TimeSpan LayerActiveDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// "Tuning layer active", last of all, after its key list or the explorer
    /// closes with the layer still open (#1544, ruled by Noel 2026-12-27).
    /// Queued and not interrupting, so it follows what the reader and Home say
    /// about where the operator came back to. The "Listening on" line gives way
    /// to it (<c>MainWindow.RunReturnToAppLanding</c>). Silent when another
    /// help surface has opened, which says this itself when it closes.
    /// </summary>
    private void SayLayerStillActive(Radios.ValueSubLayer? layer, string context)
    {
        if (layer == null) return;

        void Say()
        {
            if (!ReferenceEquals(_valueLayer, layer) || !layer.IsLive || KeyHelpSurfaces.IsOpen) return;
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("leader.help.layer_active", ("layer", KeyLayerHelp.LayerTitle(context))),
                Radios.Speech.SpeechIntent.Queue, Radios.VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.LayerActive,
                stillValid: () => ReferenceEquals(_valueLayer, layer) && layer.IsLive);
        }

        OnceTheReaderHasLanded(Say);
    }

    /// <summary>Run it <see cref="LayerActiveDelay"/> from now, when a window has just closed.</summary>
    private void OnceTheReaderHasLanded(Action say)
    {
        var mw = _context.GetMainWindow();
        if (mw == null) { say(); return; }   // no window to settle: the windowless tests
        var timer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle, mw.Dispatcher)
        { Interval = LayerActiveDelay };
        timer.Tick += (_, _) => { timer.Stop(); say(); };
        timer.Start();
    }

    /// <summary>
    /// For a windowless test of the noise layer's H road (#741): answers the
    /// gate for the three gated switches in place of the radio, which a test
    /// cannot connect. Null in the product.
    /// </summary>
    internal static Func<Radios.RadioCapability, Radios.CapabilityBlock>? NoiseLayerGateOverride { get; set; }

    /// <summary>
    /// Shift+slash inside a layer: the JJ key tree explorer, landed on this
    /// layer (#519) — the same door the top-level slash opens, from inside.
    /// </summary>
    private bool TryOpenLayerExplorer(string context)
    {
        _context.Trace("Layer explorer: " + context);
        var layer = _valueLayer;
        OnMainDispatcher(() =>
        {
            Dialogs.KeyExplorerDialog.Open(context);
            SayLayerStillActive(layer, context);
        });
        return true;
    }

    /// <summary>
    /// The recovery line for a letter a layer did not take that is one
    /// modifier from one it does — "B is not a key in the Audio layer.
    /// Ctrl+B: Binaural receive on or off." Null when the letter is no near
    /// miss, which is the engine's signal to close and let it travel (#547).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The leader's #206 answer, given to the layers that needed it more: the
    /// audio layer's whole grammar is plain-letter picks against Ctrl
    /// toggles, so a slipped modifier is its single most predictable mistake,
    /// and until this it was the one mistake that ended the mode without
    /// saying why. Noel pressed a bare B reaching for binaural and the layer
    /// was simply gone.
    /// </para>
    /// <para>
    /// The words come from the layer's own inventory rows — the table H lists
    /// and the explorer draws — so a re-lettering changes the recovery line
    /// with everything else, and nothing here needs re-writing when Noel
    /// rules the provisional map (#524).
    /// </para>
    /// <para>
    /// The sentence is built at the verbosity of the moment, like the
    /// leader's: the alternative is Chatty's, because naming what to press
    /// instead is a hint and Terse is values and transitions. Below Chatty
    /// the engine's refusal tone is usually the whole answer anyway (#528) —
    /// it decides, not this method. That tone is the one the operator already
    /// knows from a wrong-axis arrow, and it means the same thing here: the
    /// key was refused and the layer is still there.
    /// </para>
    /// <para>
    /// The layer is named through <see cref="KeyLayerHelp.LayerName"/>, the
    /// same mid-sentence form the H list opens with, so the two cannot come
    /// to call one layer by two names.
    /// </para>
    /// </remarks>
    private static string? LayerNearMiss(string context, Keys pressed)
    {
        if (!KeyInventory.TryFindLayerNearMiss(context, pressed, out string alt, out string what))
            return null;

        // The recovery alone. The refusal earcon has already said the key did
        // nothing; naming the layer the operator is standing in, and the key
        // they just pressed, tells them only what they knew. (A citation
        // "#558" stood here; it names no task — see #616.) Like the leader's
        // near-miss, this NAMES the neighbour and executes nothing (#695).
        return Radios.Lexicon.Get("audio.value_layer.near_miss",
            ("alt", alt), ("what", what));
    }

    /// <summary>
    /// The recovery line for a key a value layer refused and kept inside
    /// (#778): no near miss, nothing picked to list for, so the layer says
    /// what to press instead. Named through <see cref="KeyLayerHelp.LayerName"/>
    /// like the near miss, so the three layers cannot call themselves by two
    /// names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The engine says WHY it refused — a key that is not one of this
    /// layer's, or a digit, which would start typed entry — and the words
    /// follow the reason. Both sentences are Noel's, ruled 2026-10-19 14:33
    /// and 14:34 (<c>audio.value_layer.unknown_key</c>,
    /// <c>audio.value_layer.typed_number</c>); the lexicon's <c>{layer}</c>
    /// is the layer's title ("Audio layer"), so the assembled sentence reads
    /// "Not a key in the Audio layer. Press H to list available keys for
    /// this layer." exactly as he gave it.
    /// </para>
    /// <para>
    /// Since #778b a refused key includes a real hotkey such as Ctrl+F: the
    /// only ways out of a layer are Enter, Escape and the JJ key. A key
    /// that stays in the layer is answered in the layer's voice, which is
    /// what lets an operator tell "still in the audio layer" from Home's
    /// "Z does nothing on the Frequency field" — the two sentences Noel could
    /// not tell apart on 2026-10-19 because the first was never spoken.
    /// </para>
    /// </remarks>
    private static string LayerUnknownKey(string context, Keys pressed, Radios.ValueLayerRefusal why)
    {
        // In a layer that takes typed numbers, what is picked is the reason;
        // in the filter layer that is an edge or width no key has named yet,
        // so the answer is the one an arrow that names none gets (#778).
        if (why == Radios.ValueLayerRefusal.TypedEntry && context == KeyInventory.FilterLayerContext)
            return Radios.Lexicon.Get("audio.filter_layer.no_verb");
        string key = why == Radios.ValueLayerRefusal.TypedEntry
            ? context is KeyInventory.AudioLayerContext or KeyInventory.NoiseLayerContext
                ? "audio.value_layer.no_number_here" : "audio.value_layer.typed_number"
            : "audio.value_layer.unknown_key";
        return Radios.Lexicon.Get(key, ("layer", KeyLayerHelp.LayerName(context)));
    }

    /// <summary>
    /// The fine-step sentence a typed number hears after the ruled one
    /// (#778): Shift with the arrows is the fine step in a layer that picks
    /// by letter. The engine appends it only where that is true of what is
    /// picked, so this owns the words and nothing else.
    /// </summary>
    private static string LayerFineStep()
        // Approved by Noel 2026-10-21 06:34. His 14:33 ruling asked for "a
        // fine-step sentence"; it is appended to the typed-number sentence
        // because that is the sentence already telling the operator to use
        // the arrows.
        => Radios.Lexicon.Get("audio.value_layer.fine_step");

    /// <summary>
    /// What a live value layer should do with a key that is not one of its
    /// own, as far as acting in place goes (#778, #778b round two).
    /// </summary>
    internal enum InPlaceVerdict
    {
        /// <summary>Not an in-place key: the layer refuses it like any other.</summary>
        NotInPlace,

        /// <summary>
        /// THIS KeyCommands instance dispatches it itself, from a row in its
        /// own table: let it go, layer kept, and DoCommand runs the row.
        /// </summary>
        ActsHere,

        /// <summary>
        /// An in-place chord with no row in this instance's table. Its only
        /// handler is the main window's own branch, and by the time a layer is
        /// asked about it that branch has already passed on it: refuse it,
        /// layer kept, and say why.
        /// </summary>
        NotFromHere,
    }

    /// <summary>
    /// ONE verdict per key, so the pass-through and the refusal sentence
    /// cannot disagree, and it asks only what THIS instance can deliver.
    /// Everything else the layer does not bind is refused (Noel, 2026-10-19
    /// 14:35: the only ways out are Enter, Escape and the JJ key).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key acts in place only if this instance's OWN key table has a row for
    /// it, because then <see cref="DoCommand(Keys, bool)"/> runs that row
    /// itself, on whichever route the press came by. That covers the verbosity
    /// cycle, looked up live, so a remap is honoured. No form is named here;
    /// the table is the answer (#778b round three, Codex B2).
    /// </para>
    /// <para>
    /// Ctrl+Space and Shift+Space have no row in any table. On Home their
    /// handler is <c>MainWindow_PreviewKeyDown</c> step 3, which runs BEFORE
    /// the main window first asks a layer anything (step 4); the shell's
    /// ProcessCmdKey sees only what WPF left unhandled. So on Home, with the
    /// radio on and focus in the Home fields, those chords key the radio
    /// without the layer ever being asked, and the layer stays open: that is
    /// the in-place behaviour.
    /// In a WPF dialog (#778c; Noel, 2026-10-21 06:30) Ctrl+Space and
    /// Shift+Space are taken by <see cref="DialogTransmitKeys"/> in the Window
    /// class handler, ahead of the layer: Ctrl+Space KEYS THE RADIO through
    /// the same edges Home uses, and Shift+Space is refused there for now,
    /// with the door's own tone and sentence, until the dialog lock has been
    /// measured at the bench (round three; Noel 10:55). A layer in a dialog
    /// is never asked about them any
    /// more, except with an editable text box focused, where Shift+Space is
    /// the text box's (Noel 06:42) and a live layer then refuses it like any
    /// key it does not take (Noel 06:34: "if the layer's open, the layer is
    /// open"). When a layer IS asked about a Space chord, it is because
    /// nothing would act on it: the WinForms log form, which has no Window
    /// class handler and no transmit branch, or Home with focus outside the
    /// Home fields or the radio powered off. Letting it go there would only
    /// hand a transmit chord to the focused control (Codex, #778b, B1 and
    /// B2), so it is refused out loud instead.
    /// </para>
    /// <para>
    /// The brackets are not in-place keys. Inside a layer they are the layer's
    /// (Noel, 2026-10-21 06:37): the filter layer moves the filter with them,
    /// the noise layer steps favourites, and a layer that binds none refuses
    /// them. On Home step 2 gives a bracket to the live layer before it would
    /// move the filter (<see cref="OfferKeyToLiveLayerFirst"/>).
    /// </para>
    /// <para>
    /// Round two asked the ROUTE (fromDialog) instead. That was true for WPF
    /// dialogs and false for the log form, which calls the main route's
    /// one-argument DoCommand from a table without the main window's
    /// handlers. The table cannot be wrong about what this instance dispatches.
    /// </para>
    /// </remarks>
    internal InPlaceVerdict InPlaceVerdictFor(Keys k)
    {
        var row = Lookup(k);
        if (row?.KeyDef.Id == CommandValues.CycleVerbosity) return InPlaceVerdict.ActsHere;
        if (!IsInPlaceChord(k)) return InPlaceVerdict.NotInPlace;
        return row != null ? InPlaceVerdict.ActsHere : InPlaceVerdict.NotFromHere;
    }

    /// <summary>The engine's pass-through question (#778): does this key act in place here?</summary>
    private bool ActsInPlaceInsideALayer(Keys k)
        => InPlaceVerdictFor(k) == InPlaceVerdict.ActsHere;

    /// <summary>
    /// The very short true sentence for an in-place key a layer is asked
    /// about when nothing here would act on it (#778b): push to talk or the
    /// transmit lock. Spoken at Chatty after the low refusal
    /// tone; below Chatty the tone is the whole answer (Noel, 2026-10-19
    /// 20:55: "the tone really should be enough, similar to the DMR radios
    /// that beep when they can't transmit"). When the tone cannot sound
    /// (earcons off, or the Commands and confirmations category off) it is
    /// spoken at every level, Off included, so the refusal is never silent
    /// (Noel, 21:18: "yes, we'd need to let the user know somehow"). It does
    /// NOT say "not a key in this layer", which is false for push to talk.
    /// </summary>
    /// <remarks>
    /// Since #778c the push-to-talk and lock sentences are no longer reached
    /// from a WPF dialog through the LAYER: <see cref="DialogTransmitKeys"/>
    /// takes both chords there before the layer is asked. The door itself
    /// speaks the lock sentence for every Shift+Space it takes (round three:
    /// the dialog lock waits for the bench) and the push-to-talk sentence
    /// while an Audio Check session owns the transmitter (repair round one,
    /// B3; Noel 07:38), and a live layer over an editable text box still
    /// refuses Shift+Space, which the door left to the text box. From the
    /// layer they are still reached in the WinForms
    /// log form (no Window class handler, no transmit branch) and on Home when
    /// its own gate has passed on the chord (focus outside the Home fields, or
    /// the radio powered off).
    /// </remarks>
    private string? LayerKeyUnavailableHere(Keys k)
    {
        if (InPlaceVerdictFor(k) != InPlaceVerdict.NotFromHere) return null;
        // Noel's wording (#778, 2026-10-21): "You can't use <function> here.";
        // "here" rather than "this window", because on the main window it is
        // focus, not the window, that decides.
        string key = (k & Keys.Modifiers) == Keys.Control
            ? "audio.value_layer.ptt_not_here" : "audio.value_layer.lock_not_here";
        return Radios.Lexicon.Get(key);
    }

    /// <summary>
    /// The chords that act in place around a live layer, as the windows
    /// handle them ahead of the key registry: Ctrl+Space (hold to talk; its
    /// release is a key-UP and never reaches a layer) and Shift+Space (the
    /// transmit lock, which also unlocks). On Home that is
    /// <c>MainWindow_PreviewKeyDown</c> step 3; in a WPF dialog it is
    /// <see cref="DialogTransmitKeys"/> (#778c).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The bracket filter keys were here until 2026-12-27 and are gone by
    /// Noel's ruling of 2026-10-21 06:37: "When you're in a layer, brackets
    /// shouldn't adjust filters unless you're in a layer that could adjust the
    /// filters ... a random layer shouldn't do filters." The filter layer binds
    /// them itself (<see cref="FilterLayerBrackets"/>).
    /// </para>
    /// <para>
    /// Escape while transmitting is not here because it never reaches the
    /// layer: the main window unkeys on it before asking the registry, and
    /// the dialog route drops the layer and lets it through
    /// (<c>AnyWindowPreviewKeyDown</c>).
    /// </para>
    /// </remarks>
    internal static bool IsInPlaceChord(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        Keys mods = k & Keys.Modifiers;
        return code == Keys.Space && (mods == Keys.Control || mods == Keys.Shift);
    }

    /// <summary>
    /// Is a key a command once a layer lets go of it? The live registry, so a
    /// remap is honoured — the same question and the same source as
    /// <see cref="Lookup(Keys)"/>'s own dispatch (#547).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Since #778b this decides only WHICH SENTENCE a refused key hears, never
    /// whether it leaves: every key a layer does not take is refused. A key
    /// that is a command out here (Shift+M, mute all slices) was pressed on
    /// purpose, so it is not offered a near miss inside the layer; one that
    /// is not, and sits a modifier from a key the layer binds, is.
    /// </para>
    /// <para>
    /// It answers for OUR vocabulary — the key table — and THE KEY TABLE IS
    /// NOT THE WHOLE KEY MAP. <c>MainWindow_PreviewKeyDown</c> handles push to
    /// talk, the transmit lock, Escape while transmitting and the bracket
    /// filter keys in branches of its own with no registry rows, and the Home
    /// field handlers bind most of the alphabet per field. So a "no" from here
    /// is not evidence that a key means nothing, and nothing uses it as such:
    /// the keys that must keep working inside a layer are named in
    /// <see cref="IsInPlaceChord"/>.
    /// </para>
    /// </remarks>
    private bool MeansSomethingOutsideTheLayer(Keys k) => Lookup(k) != null;

    /// <summary>
    /// Run a surface on the main window's dispatcher — a key can reach the
    /// leader or a layer from any window's handler — or directly when there
    /// is no main window to marshal onto.
    /// </summary>
    private void OnMainDispatcher(Action action)
    {
        var mw = _context.GetMainWindow();
        if (mw != null) mw.Dispatcher.Invoke(action);
        else action();
    }

    /// <summary>
    /// Route one key to the live value sub-layer, handling what only the
    /// host can: a vanished radio, and the Ctrl+J hand-off to a fresh
    /// leader chord (volume mode's precedent).
    /// </summary>
    private Radios.ValueLayerKeyResult DoValueLayerKey(Keys k, bool firstRefusalOnly = false)
    {
        var layer = _valueLayer!;

        // Radio gone under the layer — close it out loud, write nothing.
        if (_context.GetRigControl() == null)
        {
            _valueLayer = null;
            layer.Drop();
            LeaderNoRadio();
            return Radios.ValueLayerKeyResult.Handled;
        }

        if (StopLayerTune(k)) return Radios.ValueLayerKeyResult.Handled;
        var result = firstRefusalOnly ? layer.OfferFirst(k) : layer.HandleKey(k);
        switch (result)
        {
            case Radios.ValueLayerKeyResult.Closed:
            case Radios.ValueLayerKeyResult.ClosedPassThrough:
                _valueLayer = null;
                break;

            case Radios.ValueLayerKeyResult.ClosedHandOff:
                // Ctrl+J: the layer confirmed silently; arm the leader
                // exactly as if pressed from anywhere else.
                _valueLayer = null;
                _leaderKeyActive = true;
                EarconPlayer.LeaderEnterTone();
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("leader.armed"),
                    Radios.VerbosityLevel.Terse, true);
                return Radios.ValueLayerKeyResult.Handled;
        }
        return result;
    }

    private void LeaderNoRadio()
    {
        EarconPlayer.LeaderInvalidTone();
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical);
    }

    /// <summary>
    /// Ctrl+J, Alt+K — the dedicated mic-audio query (Audio Arc Keys Track,
    /// 2026-08-11). Speaks ONLY verdict and level, context-aware: live
    /// recent peak while transmitting, the last transmit's peak while
    /// receiving. This is the binding an operator rides while adjusting mic
    /// gain, and because leader chords are not mnemonics it works inside
    /// the Audio Workshop where Alt+Shift+S used to get eaten.
    /// Wording mirrors the Home expander's readout field so the two
    /// surfaces never disagree.
    /// </summary>
    private void SpeakMicCheck()
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }

        string msg;
        if (rig.Transmit && rig.ScMicRecentDb > -140f)
            msg = FormatMicVerdict(rig.ScMicRecentDb);
        else if (rig.Transmit)
            msg = Radios.Lexicon.Get("audio.mic.no_reading_yet");
        else if (rig.ScMicMaxDb > -140f)
            msg = FormatMicVerdict(rig.ScMicMaxDb, lastTransmit: true);
        else
            msg = Radios.Lexicon.Get("audio.mic.transmit_to_measure");
        Radios.ScreenReaderOutput.Speak(msg, Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Ctrl+J, Ctrl+G — arm or disarm the TX test tone from anywhere (Audio Arc
    /// Keys Track, 2026-08-11). Drives the FlexBase engine Track C built
    /// (TxToneStart/Stop); the Audio Workshop is NOT touched. Behaviour
    /// deliberately mirrors the Workshop's checkbox: path trouble REFUSES
    /// to arm (arming "successfully" while something else keeps
    /// transmitting is the meter-that-lied failure class), a tone outside
    /// the TX filter passband arms-and-warns loudly, and every key-down
    /// while armed announces that the tone is riding it.
    /// </summary>
    private async void ToggleTxTone()
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }

        if (rig.TxToneEngaged)
        {
            bool voxRestored = rig.TxToneStop();
            // Clear the key-down rider. If the Workshop installed its own
            // hook it is self-guarded (returns null once disengaged), so a
            // plain clear is safe either way; the Workshop re-installs on
            // its next arm.
            PttSafetyController.KeyDownAnnouncementExtra = null;
            EarconPlayer.FeatureOffTone();
            Radios.ScreenReaderOutput.Speak(RecorderControls.ToneDisarmed(voxRestored),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        string trouble = rig.TxTonePathTrouble;
        if (!string.IsNullOrEmpty(trouble))
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("audio.tx_tone.not_armed", ("trouble", trouble)),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        // The operator's saved tone settings — per-operator on purpose:
        // the frequency is a hearing choice and does not change with the rig.
        var cfg = _context.GetMainWindow()?.CurrentAudioConfig;
        int freq = cfg?.TxToneFrequencyHz ?? 440;
        int level = cfg?.TxToneLevelDb ?? -10;
        rig.TxToneFrequency = freq;
        rig.TxToneLevelDb = level;
        bool voxWasOn = rig.CurrentVoxSettingIfOn() == Radios.FlexBase.VoxSetting.SimpleVox;
        if (!await rig.TxToneStartAsync())
        {
            Radios.ScreenReaderOutput.Speak(RecorderControls.ToneVoxPauseRefusal,
                Radios.VerbosityLevel.Critical, true);
            return;
        }
        if (!ReferenceEquals(rig, _context.GetRigControl()))
        {
            rig.TxToneStop();
            return;
        }

        // Same key-down honesty the Workshop provides: every transmit path
        // announces the tone is riding it. The closure reads the rig live
        // and returns null once disengaged, so a stale hook is harmless.
        PttSafetyController.KeyDownAnnouncementExtra =
            () => BuildLeaderToneAnnouncement(_context.GetRigControl());

        string line = RecorderControls.ToneArmed(freq, voxWasOn);
        if (freq < rig.TXFilterLow || freq > rig.TXFilterHigh)
        {
            line += Radios.Lexicon.Get("audio.tx_tone.outside_filter_warning",
                ("freq", freq), ("low", rig.TXFilterLow), ("high", rig.TXFilterHigh));
            EarconPlayer.Warning2Beep();
        }
        else
        {
            EarconPlayer.FeatureOnTone();
        }
        Radios.ScreenReaderOutput.Speak(line, Radios.VerbosityLevel.Critical, true);
    }

    /// <summary>
    /// The key-down announcement for a leader-armed tone. Re-checks the
    /// path and passband at the moment of key-down, because both can have
    /// changed since arming. Null when the tone is not engaged.
    /// </summary>
    private static string? BuildLeaderToneAnnouncement(Radios.FlexBase? rig)
    {
        if (rig == null || !rig.TxToneEngaged) return null;
        string trouble = rig.TxTonePathTrouble;
        if (!string.IsNullOrEmpty(trouble))
            return Radios.Lexicon.Get("audio.tx_tone.armed_not_going_out", ("trouble", trouble));
        int freq = (int)rig.TxToneFrequency;
        string line = Radios.Lexicon.Get("audio.tx_tone.riding_transmit", ("freq", freq));
        if (freq < rig.TXFilterLow || freq > rig.TXFilterHigh)
            line += Radios.Lexicon.Get("audio.tx_tone.riding_outside_filter_warning");
        return line;
    }

    private void ToggleLeaderDSP(string label, Func<FlexBase.OffOnValues> getter, Action<FlexBase.OffOnValues> setter)
    {
        var rig = _context.GetRigControl();
        if (rig == null) { LeaderNoRadio(); return; }

        var current = getter();
        var newVal = rig.ToggleOffOn(current);
        setter(newVal);
        ToggleFeedback.Announce(label, newVal == FlexBase.OffOnValues.on);
    }

    private void SpeakRXFilterWidth()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical);
            return;
        }
        Radios.ScreenReaderOutput.Speak(
            FilterReport("audio.filter.rx_report", rig.FilterLow, rig.FilterHigh),
            Radios.VerbosityLevel.Terse);
    }

    private void SpeakTXFilterWidth()
    {
        var rig = _context.GetRigControl();
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), Radios.VerbosityLevel.Critical);
            return;
        }
        Radios.ScreenReaderOutput.Speak(
            FilterReport("audio.filter.tx_report", rig.TXFilterLow, rig.TXFilterHigh),
            Radios.VerbosityLevel.Terse);
    }

    /// <summary>
    /// Ctrl+J, Ctrl+D — start or stop a detailed capture.
    ///
    /// The chord exists because the Settings dialog may be part of the problem
    /// being captured, and because the moment worth recording is rarely a
    /// moment when you can go looking for a menu. Same implementation, same
    /// spoken confirmations, as the Diagnostics tab's button and the Command
    /// Finder command — one behaviour with three doors, not three behaviours.
    /// </summary>
    private void ToggleDetailedCaptureFromChord()
    {
        if (!DiagnosticsBridge.IsAvailable)
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.diagnostics.capture_unavailable"),
                Radios.VerbosityLevel.Critical);
            return;
        }
        // The tone moved into ToggleCapture itself (#128 sweep audit,
        // 2026-08-21). It used to live here, which meant the chord toned and
        // the Diagnostics-tab button and Command Finder command — the other
        // two doors into the same choke — were silent. All three doors now
        // inherit the earcon-first behaviour from the one place the state
        // actually changes.
        DiagnosticsBridge.ToggleCapture(DiagnosticsBridge.ChordDoor);
    }

    /// <summary>
    /// Ctrl+J, Alt+R — read the problems recorded this session.
    ///
    /// This chord is the whole reason the failure-moment window could be
    /// deleted (#100). A failure now announces itself once, quietly, over the
    /// top of nothing — and if the operator misses that announcement, this key
    /// is how they ask what they missed. Noel's objection to Windows toast was
    /// never that it is quiet; it is that it is EPHEMERAL, so the answer is
    /// retrievability, not volume.
    ///
    /// An empty list opens no window and says so. A window whose entire content
    /// is "nothing to see" is a window the operator has to close for no reason —
    /// and opening one would flush the speech queue to deliver less information
    /// than the sentence it destroyed.
    /// </summary>
    private void ShowRecordedProblemsFromChord()
    {
        try
        {
            var mw = _context.GetMainWindow();
            if (mw != null)
                mw.Dispatcher.Invoke(() => Dialogs.ProblemsDialog.ShowOrSpeakEmpty());
            else
                Dialogs.ProblemsDialog.ShowOrSpeakEmpty();
        }
        catch
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.diagnostics.problems_list_failed"),
                Radios.VerbosityLevel.Critical);
        }
    }

    /// <summary>
    /// Ctrl+J, Alt+O — read out everything expensive that is currently running.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The on-demand read of the register (#253). A sighted operator answers
    /// this question by looking at a recording indicator, a moving meter and a
    /// panel that is obviously open. This is that glance.
    /// </para>
    /// <para>
    /// <b>It does not poll for thresholds first.</b> Tempting — the operator is
    /// right here — but a bound crossing would then be announced on top of the
    /// answer they actually asked for, and the threshold read exists precisely
    /// so that nobody has to ask.
    /// </para>
    /// <para>
    /// Interrupts, because it is an answer to a keypress. Never silent: an
    /// empty register still says so, since silence reads as the key not
    /// working.
    /// </para>
    /// </remarks>
    private void SpeakRunningCostsFromChord()
    {
        try
        {
            _context.Trace("Leader:running costs");
            Radios.ScreenReaderOutput.Speak(
                Radios.RunningCostRegister.DescribeForSpeech(),
                Radios.VerbosityLevel.Critical, true);
        }
        catch
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("logging.running.unavailable"),
                Radios.VerbosityLevel.Critical);
        }
    }

    /// <summary>
    /// Ctrl+J, Ctrl+Q — start or stop the QSO signal analyzer (#271).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Starting needs a radio; stopping deliberately does not, so a capture
    /// can always be ended — including after a disconnect, when the buffer
    /// still holds a window worth reporting on.
    /// </para>
    /// <para>
    /// The stop headline interrupts at Critical, because it is the answer to
    /// a keypress — the same contract as Ctrl+J, Alt+O. The detail report is
    /// baked into the saved capture; nothing here renders it.
    /// </para>
    /// </remarks>
    private void ToggleQsoSignalCaptureFromChord()
    {
        try
        {
            if (Radios.SignalCapture.QsoSignalCaptureController.IsRunning)
            {
                _context.Trace("Leader:QSO capture stop");
                var result = Radios.SignalCapture.QsoSignalCaptureController.Stop(
                    "stopped by you", out bool saved);
                EarconPlayer.FeatureOffTone();
                // A lost race with the exit-path stop leaves nothing to report.
                if (result == null) return;
                Radios.ScreenReaderOutput.Speak(
                    Radios.SignalCapture.QsoSignalHeadline.Compose(
                        result.Analysis, result.Record.CaptureId, saved,
                        // The capture's own band, so the headline and the saved
                        // report can never name different S-units for it (#296).
                        Radios.SMeterReading.BandFor(result.Record.FrequencyHz)),
                    Radios.VerbosityLevel.Critical, true);
                return;
            }

            var rig = _context.GetRigControl();
            if (rig == null)
            {
                LeaderNoRadio();
                return;
            }

            _context.Trace("Leader:QSO capture start");
            Radios.SignalCapture.QsoSignalCaptureController.Start(rig);
            EarconPlayer.FeatureOnTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.qso.started"),
                Radios.VerbosityLevel.Critical, true);
        }
        catch
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.qso.failed"),
                Radios.VerbosityLevel.Critical);
        }
    }

    /// <summary>
    /// The keys that open the JJ key's two help doors (#514, #519): H lists
    /// the commands, the slash key opens the explorer. These, and Escape, are
    /// the only keys the layer stays armed for after an unknown key (#303),
    /// because they are the keys the unknown-key sentence names — and all of
    /// them lead OUT.
    /// </summary>
    /// <remarks>
    /// Both arrival forms of the slash key, deliberately. "?" is Shift+/ on a
    /// US layout and arrives as <c>Oem2 | Shift</c>; the bare <c>Oem2</c> twin
    /// is carried for the same reason <see cref="DoLeaderCommand"/> carries
    /// it — a bare Oem case alone never fires, which is exactly how the
    /// advertised "?" sat dead for months (#183).
    /// </remarks>
    private static bool IsLeaderHelpKey(Keys k) =>
        k == Keys.H || k == Keys.Oem2 || k == (Keys.Oem2 | Keys.Shift);

    /// <summary>
    /// The chord the last near miss named (#693), while the layer is armed
    /// after it. False after an unknown key, which names no chord.
    /// </summary>
    private bool IsNearMissChord(Keys k) =>
        (_leaderNearMissChord != Keys.None && k == _leaderNearMissChord)
        || (_leaderNearMissSecondChord != Keys.None && k == _leaderNearMissSecondChord);

    /// <summary>
    /// Close the leader layer the way Escape closes it: descending tone, then
    /// "Cancelled". One place, so the help-armed exit and the ordinary exit
    /// can never start sounding different from each other.
    /// </summary>
    private void LeaderCancel()
    {
        EarconPlayer.LeaderCancelTone();
        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("leader.cancelled"), Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// JJ key slash — the JJ key explorer (#519): a map of every layer and
    /// its keys that an operator moves through at their own pace, the answer
    /// to "what can I press?" that a one-breath recitation cannot be (#158).
    /// </summary>
    /// <remarks>
    /// <para><b>Sprint 44 Track K built the explorer on its own branch, and
    /// its published entry point is <c>KeyExplorerDialog.Open()</c>; this
    /// method is where that call goes at the merge.</b> Track J owns the
    /// binding (the slash key in <see cref="DoLeaderCommand"/> and in the
    /// help-armed dispatch), Track K owns the surface, and the two branches
    /// cannot see each other — so until they meet, the slash key gives the
    /// same list H gives, the explorer's content in the only shape this
    /// branch has, rather than dead-ending. Replace the body, keep the name:
    /// both call sites and JjKeyGrammarTests depend on it. Marshal onto the
    /// main window's dispatcher the way Track K's <c>LeaderKeyHelp</c> does,
    /// because this can be reached from a dialog's key handler.</para>
    /// <para>The inventory row already describes the destination, so the
    /// Command Finder, the Keys dialog and the explorer itself (which reads
    /// the inventory) need no re-wording when the body changes.</para>
    /// </remarks>
    private void OpenKeyExplorer()
    {
        EarconPlayer.LeaderHelpTone();
        // Sprint 44 integration pass. Track J left this body calling
        // LeaderKeyHelp() as its merge point for Track K's explorer, and
        // wrote the instruction down; the merge did the first half of that
        // note and not the second, so JJ key slash gave the LIST — the same
        // surface H already opens — for the whole of Sprint 44. #519 is
        // explicit that these are two doors: H lists this layer's commands,
        // slash walks the tree of every layer.
        OnMainDispatcher(() => Dialogs.KeyExplorerDialog.Open(KeyLayerHelp.LeaderContext));
    }

    /// <summary>
    /// JJ key H — this layer's commands. Under #519 (Sprint 44 Track K) this
    /// becomes a navigable list rather than a recitation.
    /// </summary>
    private void LeaderKeyHelp()
    {
        EarconPlayer.LeaderHelpTone();
        // Sprint 44 Track K (#158, #519): a navigable list, no longer a
        // recitation. Until now this spoke KeyInventory.LeaderHelpSpeech() —
        // 1,576 characters, 255 words, thirty items, 51 to 85 seconds of
        // speech with no way back. KeyLayerHelp reads the same table, says
        // the count first, speaks a short layer and lists a long one. This
        // layer is long. The tone stays here: it is this chord's cue, and a
        // layer's own H plays its own.
        OnMainDispatcher(() => KeyLayerHelp.Present(KeyLayerHelp.LeaderContext));
    }

    // ────────────────────────────────────────────────────────────────
    //  The JJ key from another program (#307, Sprint 48 Track B)
    // ────────────────────────────────────────────────────────────────
    //
    //  SystemWideKeys' hook sees Ctrl+Shift+J and the key after it while
    //  some other program has the keyboard, swallows both, and posts them
    //  here on the UI dispatcher. These are the SAME layer with a second
    //  door: the second key goes through DoLeaderCommand exactly as an
    //  in-window Ctrl+J, letter does, so whatever the layer learns to do —
    //  Track A's message slots included — works from outside without a
    //  line changing here. Two things differ, and only because the window
    //  is not in front of the operator: a chord that opens a LAYER brings a
    //  little window forward to take its keys (#749, LayerWindowSession and
    //  KeyCommands.LayerWindow.cs), and the help-armed state is relayed back
    //  to the hook so "H for the list, Escape to cancel" stays true from
    //  outside too.

    /// <summary>The system-wide JJ key went down: the same tone and word as Ctrl+J.</summary>
    internal static void SystemWideLeaderArmed()
    {
        var kc = _globalRoutingOwner;
        if (kc == null) return;
        kc._context.Trace("SystemWideLeader:armed");
        EarconPlayer.LeaderEnterTone();
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("leader.armed"), Radios.VerbosityLevel.Terse, true);
        // The second key is still on its way, and may open a layer (#749).
        kc.LayerWindowParts.WarmUp();
    }

    /// <summary>Escape while the system-wide layer waited: the same close as in-window Escape.</summary>
    internal static void SystemWideLeaderCancelled()
    {
        var kc = _globalRoutingOwner;
        if (kc == null) return;
        kc._context.Trace("SystemWideLeader:cancelled");
        kc._leaderHelpArmed = false;
        kc.LeaderCancel();
    }

    /// <summary>
    /// The help-armed layer let go of a key that was not H, slash or Escape,
    /// out there in another program. Mirror it here so the in-window flag
    /// cannot linger and claim a key the operator types later.
    /// </summary>
    internal static void SystemWideLeaderHelpLetGo()
    {
        var kc = _globalRoutingOwner;
        if (kc != null) kc._leaderHelpArmed = false;
    }

    /// <summary>
    /// Another program has taken the foreground from every JJ Flexible window
    /// (the shell's WM_ACTIVATEAPP, BridgeForm.vb). Let go of the in-window
    /// layer's two ONE-SHOT waiting states, quietly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why (#693 repair round, Codex's blocker of 2026-10-25).</b> After an
    /// in-window near miss the layer waits for H, slash, Escape and the chord
    /// it named, and nothing in the window ever let that go except a later
    /// key in the window. So Ctrl+J, K, then a move to a logger left the
    /// flag armed behind the operator's back: the hook had never been told,
    /// so Alt+K in the logger went to the logger, and the next H, Escape or
    /// Alt+K pressed back in this window was claimed by a layer the operator
    /// had long since left. The unknown-key arm (#303) had the same weakness
    /// and the bare Ctrl+J wait has it too, so all three go here: they are the
    /// in-window twins of the hook's own "bare waiting state"
    /// (<see cref="Radios.SystemWideKeyDecider.Waiting"/>), which is exactly
    /// what the system-wide timeout guards.
    /// </para>
    /// <para>
    /// <b>The in-window arm is deliberately NOT relayed to the hook.</b> The
    /// alternative was to tell <see cref="SystemWideKeys.NoteHelpArmed(bool, Keys)"/>
    /// about an in-window arming too, so the chord would be claimed from the
    /// logger. That is the forgotten-layer trap of #750 aimed at another
    /// program: a slip made in this window would swallow a key typed in the
    /// logger, and a relayed arm would also have the hook claim H and Escape
    /// ahead of this window's own routing while it is still in front. So
    /// "the chord works from another program too" holds where the near miss
    /// was made through the system-wide JJ key, which already relays
    /// (<see cref="SystemWideLeaderKey"/>), and only there. The system-wide
    /// layer keeps its own ruled lifetime (Noel, 2026-10-05, filed under
    /// #689): it is not cleared here, because it exists to outlive our focus.
    /// </para>
    /// <para>
    /// <b>Value layers are left alone.</b> The audio and filter layers close
    /// on Enter, Escape or the JJ key (#778's ruling) and when a JJ Flexible
    /// dialog takes the keyboard (#846, <see cref="LetGoOfLayerOutsideItsWindow"/>).
    /// How long they survive while another program has it is #750's
    /// configurable timeout, ruled and not yet built. This is not that.
    /// </para>
    /// <para>
    /// Silent, as the system-wide expiry is silent: a layer that announces its
    /// own abandonment into another program is noise. It is traced.
    /// </para>
    /// </remarks>
    public static void ApplicationDeactivated()
    {
        _globalRoutingOwner?.ReleaseOneShotWaits("another program took the foreground");
    }

    /// <summary>
    /// The body of <see cref="ApplicationDeactivated"/>, on an instance, so the
    /// window-free tests can drive it on a KeyCommands that installed no
    /// global routing.
    /// </summary>
    internal void ReleaseOneShotWaits(string why)
    {
        if (!_leaderKeyActive && !_leaderHelpArmed) return;
        _context.Trace("Leader:released (" + why + ")"
            + (_leaderKeyActive ? " waiting for the second key" : "")
            + (_leaderHelpArmed ? " help-armed" + (_leaderNearMissChord != Keys.None ? " for " + _leaderNearMissChord : "") : ""));
        _leaderKeyActive = false;
        _leaderHelpArmed = false;
        _leaderNearMissChord = Keys.None;
        _leaderNearMissSecondChord = Keys.None;
    }

    /// <summary>For the window-free tests: is the JJ key waiting for its second key?</summary>
    internal bool LeaderWaitingForSecondKey => _leaderKeyActive;

    /// <summary>For the window-free tests: is the layer waiting for H, slash or Escape (#303)?</summary>
    internal bool LeaderHelpArmed => _leaderHelpArmed;

    /// <summary>For the window-free tests: the chord a near miss named, while it is honoured (#693).</summary>
    internal Keys LeaderNearMissChordHonoured => _leaderHelpArmed ? _leaderNearMissChord : Keys.None;

    /// <summary>For the window-free tests: the second chord a near miss named, while it is honoured (#835).</summary>
    internal Keys LeaderNearMissSecondChordHonoured => _leaderHelpArmed ? _leaderNearMissSecondChord : Keys.None;

    /// <summary>
    /// The key after the system-wide JJ key, with its modifiers.
    /// </summary>
    /// <param name="k">The chord, as DoLeaderCommand switches on it.</param>
    /// <param name="fromOutside">True when another program had the keyboard at the press.</param>
    /// <param name="request">
    /// With a chord that opens a layer from another program: the keys held back
    /// from that program until the layer's window has the keyboard, and the
    /// window to go back to.
    /// </param>
    internal static void SystemWideLeaderKey(Keys k, bool fromOutside, Radios.SystemWideLayerRequest? request)
    {
        if (_globalRoutingOwner is { } owner) owner.RunSystemWideLeaderKey(k, fromOutside, request);
        else if (request != null) SystemWideKeys.DropHeldKeys(request);
    }

    /// <summary>
    /// The body of <see cref="SystemWideLeaderKey"/>, on an instance, so the
    /// window-free tests can drive it on a KeyCommands that installed no
    /// global routing.
    /// </summary>
    internal void RunSystemWideLeaderKey(Keys k, bool fromOutside, Radios.SystemWideLayerRequest? request = null)
    {
        _context.Trace("SystemWideLeader:" + k + (fromOutside ? " (another program focused)" : ""));

        _leaderKeyActive = false;
        _leaderHelpArmed = false;
        // Asked before anything is closed or opened for it.
        if (request != null && !SystemWideKeys.StillWaitedFor(request))
        {
            _context.Trace("LayerWindow: nobody is waiting for the layer any more");
            SystemWideKeys.DropHeldKeys(request);
            if (!request.CalledOff) SayLayerDidNotOpen();
            return;
        }
        var before = _valueLayer;
        try
        {
            if (request != null) CloseWhatIsLiveFirst();
            // Told to the chord, for the one that refuses by itself rather than
            // by opening a layer: the jump to Home (#1429 step 7).
            _leaderFromOutside = fromOutside;
            _openingForAnotherProgram = request != null;
            if (_layerWindow is { Ready: true }) InTheLayerWindow(k, () => DoLeaderCommand(k));
            else DoLeaderCommand(k);
        }
        finally
        {
            _leaderFromOutside = false;
            _openingForAnotherProgram = false;
            // Whatever the chord did, the hook must know whether the layer is
            // now waiting for H, slash or Escape (#303) — it is the hook that
            // sees those keys next, not this window.
            SystemWideKeys.NoteHelpArmed(_leaderHelpArmed,
                _leaderHelpArmed ? _leaderNearMissChord : Keys.None,
                _leaderHelpArmed ? _leaderNearMissSecondChord : Keys.None);
            // No layer, no window: the operator's typing is theirs again at once.
            if (request != null && _valueLayer == null) SystemWideKeys.DropHeldKeys(request);
        }

        if (!fromOutside || _valueLayer == null || ReferenceEquals(_valueLayer, before)) return;
        if (request != null) OpenLayerWindow(request);
        else
        {
            // The hook held nothing for it, so there is no way to its keys.
            DropArmedModes();
            SayLayerDidNotOpen();
        }
    }

    /// <summary>
    /// Every binding of a chord in this registry, across EVERY scope, as
    /// "command in scope" phrases — the system-wide keys dialog's first
    /// conflict layer (#307). Across every scope on purpose: a system-wide
    /// chord fires whatever mode the window is in, so no scope is exempt.
    /// </summary>
    public IReadOnlyList<string> DescribeBindingsOf(Keys key)
    {
        var result = new List<string>();
        if (key == Keys.None) return result;
        if (!KeyDictionary.TryGetValue(key, out var entries)) return result;
        foreach (var e in entries)
        {
            string description = e.KeyType == KeyTypes.CWText ? "CW Message: " + e.HelpText : e.HelpText;
            result.Add(Radios.Lexicon.Get("settings.keys.editor.conflict_scope_item",
                ("command", description), ("scope", e.Scope)));
        }
        return result;
    }

    // ────────────────────────────────────────────────────────────────
    //  Public API — Sprint 24 Phase 4 (for VB callers)
    // ────────────────────────────────────────────────────────────────

    // ────────────────────────────────────────────────────────────────
    //  Key binding validation — Sprint 24 Phase 5
    // ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Validate default key bindings for scope conflicts.
    /// Called at startup; logs any conflicts via trace output.
    /// Returns true if no conflicts found.
    /// </summary>
    public bool ValidateKeyBindings()
    {
        bool clean = true;
        var boundKeys = _defaultKeys.Where(d => d.Key != Keys.None).ToArray();

        for (int i = 0; i < boundKeys.Length; i++)
        {
            for (int j = i + 1; j < boundKeys.Length; j++)
            {
                if (boundKeys[i].Key != boundKeys[j].Key) continue;

                var s1 = boundKeys[i].Scope;
                var s2 = boundKeys[j].Scope;

                // Same scope = conflict.
                // Global + anything = conflict (Global is always active).
                // Radio + Logging = OK (never simultaneous).
                bool conflict = (s1 == s2) ||
                                (s1 == KeyScope.Global || s2 == KeyScope.Global);

                if (conflict)
                {
                    var msg = $"KEY CONFLICT: {boundKeys[i].Key} bound to " +
                              $"{boundKeys[i].Id} ({s1}) AND {boundKeys[j].Id} ({s2})";
                    _context.Trace(msg);
                    clean = false;
                }
            }
        }

        if (clean)
            _context.Trace("ValidateKeyBindings: all bindings clean, no conflicts");

        clean &= ValidateUnboundAnnotations();

        return clean;
    }

    /// <summary>
    /// Every command that defaults to no key must say why, and nothing that
    /// HAS a key may still be claiming it does not.
    /// </summary>
    /// <remarks>
    /// This is what stops task #130 from being a one-off tidy-up. The whole
    /// problem was twenty-nine unbound commands with no way to tell a
    /// deliberate silence from an oversight; a documentation table that
    /// nothing verifies becomes exactly that again in two sprints, because
    /// adding a command is easy and remembering a table is not.
    ///
    /// <para>Traced rather than thrown: a mis-annotated key table is a
    /// housekeeping fault, and refusing to start the radio over it would be a
    /// wildly disproportionate response for an operator who just wants to get
    /// on the air.</para>
    /// </remarks>
    private bool ValidateUnboundAnnotations()
    {
        bool clean = true;

        foreach (var d in _defaultKeys)
        {
            if (d.Key == Keys.None)
            {
                if (!_unboundNotes.ContainsKey(d.Id))
                {
                    _context.Trace(
                        $"UNANNOTATED UNBOUND COMMAND: {d.Id} has no default key and no entry "
                        + "in _unboundNotes. Say why it has no key — 'menu-only on purpose' and "
                        + "'nobody ever assigned one' need opposite treatment.");
                    clean = false;
                }
            }
            else if (_unboundNotes.ContainsKey(d.Id))
            {
                _context.Trace(
                    $"STALE UNBOUND NOTE: {d.Id} is bound to {d.Key} but still has an entry in "
                    + "_unboundNotes. Remove the note.");
                clean = false;
            }
        }

        var ids = new HashSet<CommandValues>(_defaultKeys.Select(d => d.Id));
        foreach (var id in _unboundNotes.Keys)
        {
            if (ids.Contains(id)) continue;
            _context.Trace(
                $"ORPHANED UNBOUND NOTE: {id} has an entry in _unboundNotes but no row in "
                + "_defaultKeys.");
            clean = false;
        }

        if (clean)
            _context.Trace(
                $"ValidateKeyBindings: all {_unboundNotes.Count} unbound commands annotated");

        return clean;
    }

    /// <summary>
    /// Exposes the context for subclass construction (e.g. LogEntry.myKeyCommands).
    /// </summary>
    public KeyCommandContext Context => _context;

    /// <summary>
    /// Get the ADIF tag for this command ID.
    /// Used by LogEntry.vb's myKeyCommands subclass.
    /// </summary>
    public string CommandIDToADIF(CommandValues id)
    {
        var kt = Lookup(id);
        return kt?.ADIFTag ?? string.Empty;
    }

    /// <summary>
    /// Toggle1 — dispatches to FlexKnob's NextValue callback.
    /// </summary>
    public void Toggle1() => _context.Toggle1();

    /// <summary>
    /// Shut down any open cluster connections.
    /// </summary>
    public void ClusterShutdown() => _context.ClusterShutdown();

    /// <summary>
    /// Display decoded CW text in the received text window.
    /// </summary>
    public void DisplayDecodedText(string text) => _context.DisplayDecodedText(text);
}
