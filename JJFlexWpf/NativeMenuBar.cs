using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Flex.Smoothlake.FlexLib;
using HamBands;
using JJFlexUpdater;
using JJTrace;
using Radios;

namespace JJFlexWpf;

/// <summary>
/// Native Win32 HMENU menu bar for ShellForm.
/// Uses P/Invoke to create real Win32 menus that screen readers (JAWS/NVDA)
/// navigate correctly — ROLE_SYSTEM_MENUBAR / ROLE_SYSTEM_MENUITEM with no
/// collapse/expand noise. Replaces the managed MenuStrip which announced
/// "collapsed"/"expanded" identically to the old WPF Menu.
///
/// Sprint 13C/13D: Shared handlers for DSP toggles, value adjustments, and
/// filter controls. Used by both Classic (ScreenFields/Operations) and
/// Modern (Slice/Filter/Audio) menu bars.
///
/// Ampersand carve-out (class-wide, #40): explicit &amp; mnemonics are FINE
/// in this file. The "no ampersands in menu labels" accessibility guideline
/// was written for WinForms MenuStrip, where screen readers read the literal
/// character; native Win32 menus render &amp; as an underlined access key and
/// NVDA reads the label cleanly. Give sibling items UNIQUE mnemonics or none
/// at all — one item with a mnemonic among bare siblings is the inconsistency
/// to avoid, not the mnemonic itself.
/// </summary>
public partial class NativeMenuBar : IDisposable
{
    #region Win32 P/Invoke

    [DllImport("user32.dll")]
    private static extern IntPtr CreateMenu();

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool SetMenu(IntPtr hWnd, IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool DrawMenuBar(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool EnableMenuItem(IntPtr hMenu, uint uIDEnableItem, uint uEnable);

    [DllImport("user32.dll")]
    private static extern uint CheckMenuItem(IntPtr hMenu, uint uIDCheckItem, uint uCheck);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ModifyMenuW(IntPtr hMenu, uint uPosition, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

    private const uint MF_STRING = 0x0000;
    private const uint MF_POPUP = 0x0010;
    private const uint MF_SEPARATOR = 0x0800;
    private const uint MF_GRAYED = 0x0001;
    private const uint MF_BYCOMMAND = 0x0000;
    private const uint MF_CHECKED = 0x0008;
    private const uint MF_UNCHECKED = 0x0000;

    public const int WM_COMMAND = 0x0111;
    public const int WM_INITMENUPOPUP = 0x0117;

    #endregion

    private readonly MainWindow _window;
    private IntPtr _hwnd;
    private IntPtr _currentMenuBar;
    private readonly Dictionary<int, Action> _handlers = new();

    /// <summary>
    /// What each command id is CALLED, so the trace can name what ran.
    /// </summary>
    /// <remarks>
    /// Added 2026-08-25. Until now only the not-yet-implemented stubs traced
    /// anything, so when a burst of commands fired unbidden on the operator's
    /// screen the trace recorded the menu being REBUILT eight times and not one
    /// command being RUN. We could watch the machinery and not the actions.
    /// Cleared and rebuilt with <see cref="_handlers"/> so a name can never
    /// belong to a different build's id.
    /// </remarks>
    private readonly Dictionary<int, string> _itemNames = new();
    // Items with dynamic checkmarks: menu item ID → (parent HMENU, state getter)
    private readonly List<(IntPtr popup, int id, Func<bool> stateGetter, string baseText, bool enabled)> _checkItems = new();
    private readonly List<(IntPtr Popup, int Id, string Label, CommandValues Command)> _modeShortcuts = new();
    private readonly Dictionary<int, Func<string>> _recorderMenuLabels = new();
    /// <summary>
    /// Ids of check items that belong to a MUTUALLY EXCLUSIVE group — one of
    /// N is on, the rest are off — rather than being independent toggles.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These get the checkmark and NOT the ": On" / ": Off" text suffix that
    /// <see cref="HandleInitMenuPopup"/> writes onto a toggle. On a toggle the
    /// suffix is the whole state; in a group of ten modes it is nine "Off"s
    /// the operator arrows through to reach one "On", which is exactly the
    /// noise that teaches somebody to stop listening. The checkmark itself is
    /// what a screen reader reports as "checked", and in a radio group that is
    /// the complete answer (#311).
    /// </para>
    /// <para>
    /// It also cannot be written safely on these items: a mode row's text is
    /// <c>"USB\tAlt+U"</c>, and appending to that puts the state inside the
    /// accelerator column.
    /// </para>
    /// </remarks>
    private readonly HashSet<int> _radioGroupItems = new();

    /// <summary>
    /// Ids of the Audio menu's noise toggles (Sprint 49 Track E follow-up D,
    /// #1018 item 1), which read name, then state, then the shortcut.
    /// </summary>
    /// <remarks>
    /// The shared toggle path writes "{text}: {state}" at the end of the whole
    /// row, so on a row with a shortcut the state landed inside the key column
    /// and was read after the chord: "On, Ctrl+J, N, N: Off". Ruled by Noel
    /// 2026-11-11 20:29 (S10, "name first", confirmed "yep"): name, state,
    /// shortcut, as in "Legacy NR, Off, Ctrl+J, N, N", for every noise row.
    /// Only these rows change; the shared suffix stays as it is for every
    /// other menu (<see cref="NoiseToggleRowText"/>).
    /// </remarks>
    private readonly HashSet<int> _noiseToggleItems = new();
    // Top-level popup handle → menu name (for screen reader announcement on open)
    private readonly Dictionary<IntPtr, string> _popupNames = new();
    /// <summary>
    /// Next menu command id. Starts at 1000 and KEEPS CLIMBING across rebuilds
    /// — it is deliberately not reset.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It used to be reset to 1000 on every rebuild, which looks like tidiness
    /// and is a trap. The menu is rebuilt on slice and connection events, from
    /// a dispatcher post, WHILE the operator is using it — eight times in one
    /// session on 2026-08-25, with a different item count every time. A
    /// WM_COMMAND already in the Windows queue when a rebuild happens carries
    /// an id from the OLD menu; with the counter reset, that id is a perfectly
    /// valid key in the NEW dictionary and invokes whatever command now owns
    /// the number.
    /// </para>
    /// <para>
    /// Letting it climb makes a stale id MISS the dictionary, so the command
    /// does nothing — a harmless failure instead of a harmful one. The reset
    /// was what converted "does nothing" into "does something else".
    /// </para>
    /// </remarks>
    private int _nextId = FirstCommandId;

    /// <summary>Below the Windows range menus reserve, above nothing.</summary>
    private const int FirstCommandId = 1000;

    /// <summary>
    /// WM_COMMAND ids are masked to 16 bits, so the counter cannot climb
    /// forever. At roughly 200 items per rebuild this is some hundreds of
    /// rebuilds away — but a wrap would silently reintroduce the collision
    /// above, so it happens deliberately and says so rather than arriving by
    /// arithmetic.
    /// </summary>
    private const int LastCommandId = 60000;

    // Feature gate state (persisted across rebuilds)
    private bool _diversityAvailable;
    private bool _escAvailable;

    // Slice event subscription tracking (to trigger menu rebuild on slice add/remove)
    private FlexBase? _subscribedRig;

    // Teardown guard (QB Track A, 2026-08-07, belt-and-suspenders from the
    // 8/05 ActiveSlice sweep): slice/connection events queue RebuildCurrentMenu
    // through the dispatcher, so a rebuild can land AFTER Dispose has
    // destroyed the menu bar — recreating Win32 menus against a dying window.
    private bool _disposed;

    public NativeMenuBar(MainWindow window)
    {
        _window = window;
    }

    private FlexBase? Rig => _window.RigControl;

    /// <summary>
    /// Filter presets for current operator. Set by ApplicationEvents.vb during radio connect.
    /// </summary>
    public FilterPresets? FilterPresets { get; set; }

    /// <summary>
    /// Attach to the form's HWND and apply the initial menu using the current UI mode.
    /// Call from ShellForm.HandleCreated.
    /// </summary>
    public void AttachTo(IntPtr hwnd)
    {
        _hwnd = hwnd;
        ApplyUIMode(_window.ActiveUIMode);
    }

    /// <summary>
    /// Rebuild the menu bar for the specified UI mode.
    /// Destroys the old menu bar and creates a fresh one with only that mode's menus.
    /// </summary>
    public void ApplyUIMode(MainWindow.UIMode mode)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        Tracing.TraceLine($"NativeMenuBar.ApplyUIMode: {mode}", TraceLevel.Info);

        // Destroy old menu bar (cascades to all submenus)
        var oldMenu = _currentMenuBar;

        // Reset handler tracking for fresh build
        _handlers.Clear();
        _itemNames.Clear();
        _checkItems.Clear();
        _recorderMenuLabels.Clear();
        _modeShortcuts.Clear();
        _radioGroupItems.Clear();
        _noiseToggleItems.Clear();
        _popupNames.Clear();

        // NOT reset — see the remarks on _nextId. Wrapped only at the 16-bit
        // ceiling, loudly, because a wrap brings the stale-id collision back
        // for one rebuild and that should never be a silent event.
        if (_nextId > LastCommandId)
        {
            Tracing.TraceLine("NativeMenuBar: command ids wrapped to "
                + FirstCommandId + " after " + _nextId
                + " — a command posted before this rebuild could now reach the "
                + "wrong handler", TraceLevel.Warning);
            _nextId = FirstCommandId;
        }

        // Build new menu bar for this mode
        _currentMenuBar = mode switch
        {
            MainWindow.UIMode.Logging => BuildLoggingMenuBar(),
            _ => BuildMenuBar()
        };

        // Swap: set new menu first, then destroy old
        SetMenu(_hwnd, _currentMenuBar);
        DrawMenuBar(_hwnd);

        if (oldMenu != IntPtr.Zero)
            DestroyMenu(oldMenu);

        // Subscribe to slice count changes so menu label stays accurate
        EnsureSliceEventSubscription();

        Tracing.TraceLine($"NativeMenuBar.ApplyUIMode: {mode} complete, {_handlers.Count} items", TraceLevel.Info);
    }

    private void EnsureSliceEventSubscription()
    {
        var rig = Rig;
        if (rig == _subscribedRig) return;
        if (_subscribedRig != null)
        {
            _subscribedRig.SliceCountChanged -= OnSliceCountChanged;
            _subscribedRig.ConnectionStateChanged -= OnConnectionStateChanged;
            _subscribedRig.OwnerProfileLoadOffered -= OnOwnerProfileLoadOffered;
            _subscribedRig.ModeChanged -= OnModeChanged;
            _subscribedRig.ActiveSliceChanged -= OnActiveSliceChanged;
        }
        if (rig != null)
        {
            rig.SliceCountChanged += OnSliceCountChanged;
            rig.ConnectionStateChanged += OnConnectionStateChanged;
            rig.OwnerProfileLoadOffered += OnOwnerProfileLoadOffered;
            rig.ModeChanged += OnModeChanged;
            rig.ActiveSliceChanged += OnActiveSliceChanged;
        }
        _subscribedRig = rig;
    }

    /// <summary>
    /// Case 3 of the 2026-09-22 ruling (#590): the owner connected to find
    /// another operator on their radio, so the profile was not loaded; that
    /// operator has now left. The load is OFFERED, in a dialog, never sent
    /// automatically — a global load rebuilds the whole station and the
    /// radio does not say when it has finished. Raised from the radio's
    /// receive thread; the dialog goes through the dispatcher. It is a
    /// JJFlexDialog (ConfirmActionDialog), so Escape is No.
    /// </summary>
    private void OnOwnerProfileLoadOffered(Radios.StationConnect.OwnerLoadOffer offer)
    {
        if (_disposed || offer == null) return;
        var rig = _subscribedRig;
        if (rig == null) return;
        _window.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed || rig != _subscribedRig || !rig.IsConnected) return;
            var confirm = new Dialogs.ConfirmActionDialog(
                Radios.Lexicon.Get("settings.profile_station.offer.title"),
                Radios.Lexicon.Get("settings.profile_station.offer.message"),
                warnings: new[] { Radios.Lexicon.Get("settings.profile_station.offer.warning") },
                question: Radios.Lexicon.Get("settings.profile_station.offer.question"),
                yesLabel: Radios.Lexicon.Get("settings.profile_station.offer.yes"),
                noLabel: Radios.Lexicon.Get("settings.profile_station.offer.no"))
            {
                Owner = System.Windows.Window.GetWindow(_window),
            };
            if (confirm.ShowDialog() != true)
            {
                Tracing.TraceLine("Owner profile load offer: declined (or Escape); nothing loaded", TraceLevel.Info);
                return;
            }
            Tracing.TraceLine("Owner profile load offer: accepted (" + offer + "); running the requested load off the UI thread", TraceLevel.Info);
            // The load waits up to the station phase for its evidence; never
            // on the UI thread. The OFFER goes with the yes: a reconnect while
            // the prompt was open makes the rig refuse it (Track G3).
            System.Threading.Tasks.Task.Run(() =>
            {
                try { rig.LoadOwnerGlobalProfileOnRequest(offer); }
                catch (Exception ex) { Tracing.TraceLine("Owner profile load on request threw: " + ex.Message, TraceLevel.Error); }
            });
        }));
    }

    private void OnSliceCountChanged()
    {
        QueueMenuRebuild("slice count changed");
    }

    private void OnConnectionStateChanged(bool connected)
    {
        QueueMenuRebuild(connected ? "connected" : "disconnected");
    }

    /// <summary>
    /// The Filter menu's preset rows are built for one mode's list (#960,
    /// batch 14 repair round 2, Codex's F1): SSB, DIGI and CW each have their
    /// own. A mode change rebuilds the menu, the same coalesced way a slice
    /// count or a connection change does, so the rows are the live mode's
    /// list; until the rebuild has run, a row's check reads off only while
    /// the live mode still uses the list the rows were built from
    /// (<see cref="Radios.FilterPresets.RowIsActive"/>). Raised on the
    /// radio's thread; the rebuild goes through the dispatcher.
    /// </summary>
    private void OnModeChanged(string mode)
    {
        QueueMenuRebuild("mode changed to " + mode);
    }

    /// <summary>
    /// Selecting another existing slice changes the mode the Filter menu's
    /// rows must follow without any mode change being reported (#960, batch 14
    /// repair round 3, Codex's F1): the radio raises the slices' Active and its
    /// ActiveSlice, never ModeChanged. The same coalesced rebuild.
    /// </summary>
    private void OnActiveSliceChanged()
    {
        QueueMenuRebuild("selected slice changed");
    }

    /// <summary>
    /// Rebuild the current mode's menu bar (e.g., after radio connects and DSP is available).
    /// Called from MainWindow.SetupOperationsMenu(). Coalesced — see
    /// <see cref="QueueMenuRebuild"/>.
    /// </summary>
    public void RebuildCurrentMenu()
    {
        QueueMenuRebuild("explicit rebuild request");
    }

    /// <summary>True while a rebuild is posted and not yet run.</summary>
    private bool _rebuildQueued;

    /// <summary>
    /// Coalesce menu rebuilds into one Background-priority dispatcher pass.
    ///
    /// Sprint 42 Track D (#395). A connect fires this from several directions
    /// inside one second: PowerNowOn's explicit SetupOperationsMenu, a
    /// SliceCountChanged per arriving slice, and ConnectionStateChanged — the
    /// menu was measured being rebuilt eight times in one session on
    /// 2026-08-25, with the operator standing in the UI. Every one of those
    /// rebuilds produced an identical result to the last one in the burst,
    /// because each rebuilds from CURRENT state. So: first request posts one
    /// rebuild at Background priority (after pending input and focus events
    /// drain), and every further request before it runs rides along for free.
    /// The rebuild itself is unchanged — same ApplyUIMode, same trace lines,
    /// same 228 items — only how many times it runs per burst.
    /// </summary>
    private void QueueMenuRebuild(string reason)
    {
        if (_disposed) return;
        Tracing.TraceLine(
            $"NativeMenuBar: rebuild queued ({reason})" + (_rebuildQueued ? " - coalesced" : ""),
            TraceLevel.Verbose);
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        _window.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(() =>
            {
                _rebuildQueued = false;
                ApplyUIMode(_window.ActiveUIMode);
            }));
    }

    /// <summary>
    /// Handle WM_COMMAND from ShellForm.WndProc. Returns true if the command was handled.
    /// </summary>
    public bool HandleWmCommand(IntPtr wParam)
    {
        int id = wParam.ToInt32() & 0xFFFF;
        if (_handlers.TryGetValue(id, out var handler))
        {
            // EVERY command invocation is traced, not just the unwired ones.
            // When a burst of commands fired unbidden on 2026-08-25 the trace
            // showed the menu being rebuilt and nothing being run, so an hour
            // went into working out what had happened. One line would have
            // answered it.
            Tracing.TraceLine("Menu command: "
                + (_itemNames.TryGetValue(id, out var name) ? name : "id " + id),
                TraceLevel.Info);

            handler();
            // Return focus to WPF content after menu action — but only when
            // it actually needs returning. This used to be an unconditional
            // _window.Focus(), which set keyboard focus on the UserControl
            // ROOT: the reader announced "JJ Flexible Radio Access Main
            // Window" after every command, and after the Connect command it
            // did so in the middle of the connect narration (#395). The
            // reclaim leaves focus alone when it survived inside the content,
            // stands down when another of our windows owns the operator, and
            // lands on Home only when focus genuinely escaped.
            _window.ReclaimFocusAfterMenuCommand();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Handle WM_INITMENUPOPUP — update checkmarks before the menu is shown.
    /// Call from ShellForm.WndProc.
    /// </summary>
    public void HandleInitMenuPopup(IntPtr wParam)
    {
        IntPtr popup = wParam;

        // The editor can change a binding without rebuilding the menu. Refresh
        // before checkmarks because ModifyMenuW replaces the item's flags.
        foreach (var row in _modeShortcuts)
        {
            if (row.Popup != popup) continue;
            string text = row.Label + ModeShortcut(_window.KeyCommandsRef, row.Command);
            if (_itemNames[row.Id] == text) continue;
            if (ModifyMenuW(popup, (uint)row.Id, MF_BYCOMMAND | MF_STRING, (UIntPtr)row.Id, text))
                _itemNames[row.Id] = text;
        }

        // Only update checkmarks that belong to this specific popup —
        // updating ALL checkmarks on every popup caused NVDA to stutter.
        foreach (var (itemPopup, id, stateGetter, baseText, enabled) in _checkItems)
        {
            if (itemPopup != popup) continue;

            // A greyed toggle has no state to report, and rewriting it here
            // would ENABLE it: ModifyMenuW replaces an item's flags outright, so
            // passing MF_STRING without MF_GRAYED quietly hands back a command
            // that cannot work. Leave the greyed label exactly as it was
            // appended — it already carries its own reason (#214).
            if (!enabled) continue;

            try
            {
                bool isOn = stateGetter();
                CheckMenuItem(itemPopup, (uint)id, MF_BYCOMMAND | (isOn ? MF_CHECKED : MF_UNCHECKED));

                // One of N, not on-or-off: the mark IS the state, and a row
                // that also said ": Off" would spend nine announcements
                // telling the operator what they did not pick. See the remarks
                // on _radioGroupItems (#311).
                if (_radioGroupItems.Contains(id)) continue;

                // A noise toggle: the state goes after the name, before the
                // shortcut column (S10).
                if (_noiseToggleItems.Contains(id))
                {
                    _itemNames[id] = baseText;
                    RewriteNoiseToggle(itemPopup, id, baseText, isOn);
                    continue;
                }

                // Update text with state suffix so screen readers always announce on/off
                string stateText = isOn ? "On" : "Off";
                string label = _recorderMenuLabels.TryGetValue(id, out var getLabel) ? getLabel() : baseText;
                _itemNames[id] = label;
                ModifyMenuW(itemPopup, (uint)id, MF_BYCOMMAND | MF_STRING, (UIntPtr)id, $"{label}: {stateText}");
            }
            catch { /* don't let state read errors block menu display */ }
        }
    }

    /// <summary>
    /// Update feature gate state. Applied during next Classic mode rebuild.
    /// </summary>
    public void UpdateFeatureGates(bool diversityAvailable, bool escAvailable)
    {
        _diversityAvailable = diversityAvailable;
        _escAvailable = escAvailable;
    }

    public void Dispose()
    {
        _disposed = true;
        if (_subscribedRig != null)
        {
            _subscribedRig.SliceCountChanged -= OnSliceCountChanged;
            // ConnectionStateChanged was subscribed alongside SliceCountChanged
            // but never unhooked here — the leaked handler was another way a
            // rebuild could fire against a disposed menu bar.
            _subscribedRig.ConnectionStateChanged -= OnConnectionStateChanged;
            _subscribedRig.ModeChanged -= OnModeChanged;
            _subscribedRig.ActiveSliceChanged -= OnActiveSliceChanged;
            _subscribedRig = null;
        }
        if (_currentMenuBar != IntPtr.Zero)
        {
            if (_hwnd != IntPtr.Zero)
                SetMenu(_hwnd, IntPtr.Zero);
            DestroyMenu(_currentMenuBar);
            _currentMenuBar = IntPtr.Zero;
        }
        _handlers.Clear();
    }

    #region Shared DSP/Control Handlers — Sprint 13C

    /// <summary>
    /// Get mode-specific filter bounds for boundary detection.
    /// Matches Slice.UpdateFilter() clamping logic.
    /// </summary>
    private (int lowMin, int highMax) GetFilterBounds()
    {
        if (Rig == null) return (0, 12000);
        string mode = Rig.Mode?.ToUpperInvariant() ?? "USB";
        return mode switch
        {
            "LSB" or "DIGL" => (-12000, 0),
            "CW" => (-12000, 12000),
            "USB" or "DIGU" or "FDV" => (0, 12000),
            _ => (-12000, 12000)
        };
    }

    /// <summary>
    /// Toggle an OffOnValues property, sound it, and speak the result.
    /// Used by NR, NB, ANF, APF, VOX, Squelch, mic boost, compander and the
    /// rest of the on-radio DSP family.
    /// </summary>
    /// <remarks>
    /// Sprint 32 Track E, #128. Every one of these settings is reachable three
    /// ways — a Home panel checkbox, a Ctrl+J leader chord, and this menu — and
    /// only two of the three made a sound. An operator learns from the Home
    /// panel that a toggle answers back, reaches the same setting from the menu
    /// and gets nothing, and that reads as the command having failed rather
    /// than as the menu being quieter. One tone here covers every item that
    /// funnels through this method, which is the argument for the funnel.
    /// </remarks>
    /// <param name="capability">
    /// The capability to ask the ladder about before speaking, or null for a
    /// switch the radio never refuses. <b>#725 on this road:</b> this method
    /// wrote, toned and announced unconditionally, so a radio that silently
    /// dropped the command still answered "on". The write is gated at the
    /// setter now; this parameter is what makes the SPEECH agree with it.
    /// Switches that run on every model pass nothing, because gating what needs
    /// no gate is how a gate stops meaning anything.
    /// </param>
    private void ToggleDSP(string label, Func<FlexBase.OffOnValues> getter, Action<FlexBase.OffOnValues> setter,
        Radios.RadioCapability? capability = null)
    {
        if (Rig == null) { SpeakNoRadio(); return; }

        if (capability != null)
        {
            string? refusal = Rig.CapabilityWriteRefusal(capability.Value);
            if (refusal != null)
            {
                EarconPlayer.LeaderInvalidTone();
                SpeakAfterMenuClose(refusal);
                return;
            }
        }

        var current = getter();
        var newVal = Rig.ToggleOffOn(current);
        if (label == "VOX" && newVal == FlexBase.OffOnValues.on && (Rig.TxToneEngaged || Rig.TxReferenceArmed))
        {
            SpeakAfterMenuClose(Rig.TxReferenceArmed
                ? "VOX disabled when reference is enabled."
                : "VOX disabled when tone is enabled.");
            return;
        }
        setter(newVal);
        ToggleFeedback.Announce(label, newVal == FlexBase.OffOnValues.on,
            message => SpeakAfterMenuClose(message));
    }

    /// <summary>
    /// Adjust an integer value by a step and speak the result. The optional
    /// unit rides the speech ("PC volume 12 dB") so the operator always hears
    /// which scale a value is on — plain numbers stay plain.
    /// </summary>
    /// <summary>
    /// Step the AGC field from the menu: the off gain while AGC is off, the
    /// threshold otherwise, decided at click time and spoken with the label
    /// that names it (#888).
    /// </summary>
    private void AdjustAgcField(int step)
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        bool offLevel = FlexBase.AgcFieldIsOffLevel(Rig.AGCSpeed);
        AdjustValue(FlexBase.AgcFieldLabel(offLevel), () => Rig.AgcFieldValue(offLevel), v => Rig.SetAgcFieldValue(offLevel, v),
            step, FlexBase.AGCThresholdMin, FlexBase.AGCThresholdMax);
    }

    private void AdjustValue(string label, Func<int> getter, Action<int> setter,
        int step, int min, int max, string unit = "")
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        int current = getter();
        int newVal = Math.Clamp(current + step, min, max);
        setter(newVal);
        string suffix = string.IsNullOrEmpty(unit) ? "" : " " + unit;
        SpeakAfterMenuClose(Radios.Lexicon.Get("audio.value.adjusted",
            ("label", label), ("value", newVal), ("suffix", suffix)));
    }

    /// <summary>
    /// Step one transmit filter edge from the Radio menu and say, after the
    /// menu closes, what FlexLib set (#747 round seven): "TX filter low 150"
    /// as before when it took the step, "TX filter 2750 to 2800, at limit"
    /// when it held it back, "TX filter unchanged at ..." when nothing moved.
    /// The items used to say the number they asked for, which FlexLib could
    /// hold back to 50 Hz from the other edge.
    /// </summary>
    private void SayTxFilterWrite(bool lowEdge, int step)
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        int current = lowEdge ? Rig.TXFilterLow : Rig.TXFilterHigh;
        int wanted = lowEdge ? Math.Clamp(current + step, 0, 9950) : Math.Clamp(current + step, 50, 10000);
        string label = lowEdge ? "TX filter low" : "TX filter high";
        var rig = Rig;   // the originating rig, from the request (round eleven)
        rig.SetTXFilter(lowEdge ? wanted : (int?)null, lowEdge ? (int?)null : wanted, applied =>
            SpeakAfterMenuClose(Radios.FilterReadouts.Tx(applied,
                (l, h) => Radios.Lexicon.Get("audio.value.adjusted", ("label", label), ("value", lowEdge ? l : h), ("suffix", "")),
                Radios.ScreenReaderOutput.CurrentVerbosity), stillTrue: TxFilterStillIs(rig, applied)));
    }

    /// <summary>
    /// How far one TX-filter menu press moves an edge — the SAME
    /// width-adaptive ladder the filter layer and the bracket chords walk by
    /// (#527). This menu hard-coded 50 Hz, which made three step rules for
    /// filter edges where at most two could be right, and meant a menu press
    /// and an arrow press inside the layer moved the same edge by different
    /// amounts.
    /// </summary>
    /// <remarks>
    /// Evaluated at CLICK time, inside each item's handler, so it follows the
    /// filter's current width. With no radio it answers the ladder's own
    /// mid-rung value and <see cref="AdjustValue"/> refuses a moment later,
    /// which is where the no-radio sentence belongs.
    /// </remarks>
    private int TxFilterStep() => Rig == null ? 50 : FreqOutHandlers.TxFilterStep(Rig);

    private void SpeakNoRadio()
    {
        Tracing.TraceLine("NativeMenuBar: no-radio guard fired", TraceLevel.Info);
        SpeakAfterMenuClose(Radios.Lexicon.Get("connect.command_needs_radio"));
    }

    /// <summary>
    /// Record the operator's answer to "what may JJ Flexible do to this
    /// radio's profiles?" (#450, #451, #499, #501). Takes effect at the next
    /// connect — the profiles that would have been touched at THIS one already
    /// were not, and acting now would be acting on an answer given after the
    /// fact.
    /// </summary>
    /// <summary>
    /// Why "Use My Transmit Audio Here" cannot be armed yet, as a label
    /// suffix, or null when it can (#680, defect 3). It needs a chosen
    /// transmit-audio profile that is STILL SAVED: until repair one any
    /// saved name enabled it, so a chosen profile deleted in the Audio
    /// Workshop left the row armable, promising a profile that no longer
    /// existed (Codex's blocker), even with none saved at all. Matched as the
    /// checkmarks below and the connect planner match it, ignoring case.
    /// DRAFT labels.
    /// </summary>
    internal static string? UseMyTransmitAudioNotYet(string? chosen, IReadOnlyCollection<string> presetNames)
    {
        if (presetNames.Count == 0) return ", no transmit audio profiles saved yet";
        if (string.IsNullOrEmpty(chosen)) return ", choose one under Which Transmit Audio first";
        foreach (var name in presetNames)
            if (string.Equals(name, chosen, System.StringComparison.OrdinalIgnoreCase)) return null;
        return ", " + chosen + " is no longer saved, choose one under Which Transmit Audio";
    }

    private void SetGuestProfileIntent(Radios.ProfileGuestIntent intent)
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        // Whether the choice was saved (#1043 F4). Both writers answer false
        // only when nothing was saved; an unchanged choice is a saved no-op.
        bool stored;
        if (intent == Radios.ProfileGuestIntent.NotAnswered)
        {
            // "Ask me at the next connect" (#680, defect 2): back to
            // unanswered, with the saved marker that keeps a known radio of
            // the operator's from being pre-answered at that connect. Not
            // RecordProfileIntent: on a radio already unanswered it writes
            // nothing, and the marker is the point. The low tone, because the
            // next connect loads nothing.
            stored = Rig.AskProfileQuestionAtNextConnect();
            if (stored) EarconPlayer.ToggleTone(false);
        }
        else
        {
            stored = Rig.RecordProfileIntent(intent);
            if (stored) EarconPlayer.ToggleTone(intent != Radios.ProfileGuestIntent.LeaveAlone);
        }
        // A choice that did not save gets no tone and no receipt, whichever of
        // the four it was: the receipt would promise what will not happen.
        if (!stored)
        {
            Tracing.TraceLine("Profiles on This Radio: " + intent + " was not saved", TraceLevel.Warning);
            // Critical: a failed save is heard at every verbosity, Off included (#1086 F8).
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.not_saved"),
                Radios.VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.ProfileGuestOutcome);
            return;   // nothing changed, so the menu's marks stand
        }

        switch (intent)
        {
            case Radios.ProfileGuestIntent.NotAnswered:
                // Protection wins (#1043 F4, J9): while radio setup protection
                // is on nothing is asked at connect, so the receipt says the
                // question waits until it is off. The marker above is saved
                // either way. Not saved: the "not_saved" branch above.
                SpeakAfterMenuClose(Radios.Lexicon.Get(
                    Radios.ProfileStewardship.AskAtNextConnectReceiptKey(Rig.ChangeNothingActive)));
                break;
            case Radios.ProfileGuestIntent.UseMyTransmitAudio:
                var chosen = Rig.LocalTransmitAudioProfileChoice;
                var saved = Rig.LocalTransmitAudioProfileNames();
                if (UseMyTransmitAudioNotYet(chosen, saved) != null)
                {
                    // No usable profile chosen: send them straight to the
                    // picker rather than leaving a dead intent, and never
                    // promise a profile that is no longer saved (repair one).
                    SpeakAfterMenuClose(saved.Count == 0
                        ? Radios.Lexicon.Get("settings.profile_guest.no_presets")
                        : string.IsNullOrEmpty(chosen)
                            ? Radios.Lexicon.Get("settings.profile_guest.why.no_local_profile")
                            : Radios.Lexicon.Get("settings.profile_guest.why.local_profile_missing", ("preset", chosen)));
                }
                else
                {
                    SpeakAfterMenuClose(Radios.Lexicon.Get(
                        "settings.profile_guest.live_audio_chosen", ("preset", chosen)));
                }
                break;
            case Radios.ProfileGuestIntent.LoadMineAndPutBack:
                SpeakAfterMenuClose(Radios.Lexicon.Get(
                    Rig.RadioIsMine
                        ? "settings.profile_guest.opted_in_mine"
                        : "settings.profile_guest.opted_in"));
                break;
            default:
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.opted_out"));
                break;
        }
        RebuildCurrentMenu();
    }

    /// <summary>
    /// Record which of the operator's transmit-audio profiles to apply live on
    /// this radio, and switch the intent to "use my transmit audio" so the
    /// choice is not left inert. Takes effect at the next connect.
    /// </summary>
    /// <remarks>
    /// The name arrives captured in a Which Transmit Audio row built while
    /// that profile existed, and the row can outlive it: delete the profile
    /// in the Audio Workshop and the row is still there to choose (#680,
    /// defect 3, repair two). So the name is checked against the profiles
    /// saved NOW, through <see cref="ChooseTransmitAudioProfile"/>, before
    /// anything is recorded or promised.
    /// </remarks>
    private void SetGuestTransmitAudioProfile(string presetName)
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        var rig = Rig;
        string receipt = ChooseTransmitAudioProfile(presetName,
            rig.LocalTransmitAudioProfileNames, rig.SetLocalTransmitAudioChoice, out bool stillSaved);
        if (stillSaved) EarconPlayer.ToggleTone(true);
        SpeakAfterMenuClose(receipt);
        RebuildCurrentMenu();
    }

    /// <summary>
    /// What choosing <paramref name="picked"/> under Which Transmit Audio
    /// does and says (#680, defect 3, repair two). The saved names are READ
    /// at the moment of choosing, never taken from when the row was built: a
    /// row for a profile since deleted records nothing new and says why,
    /// with the sentences "Use My Transmit Audio Here" already uses for the
    /// same two states. Until this repair it recorded the missing name and
    /// promised to put it on the radio at the next connect, which the
    /// connect then skipped (Codex's re-check). Matched ignoring case, as
    /// the checkmarks and the connect planner match.
    /// </summary>
    /// <param name="savedNow">Reads the operator's saved profile names.</param>
    /// <param name="record">Records the choice; called only when it is still saved.</param>
    /// <param name="stillSaved">True when the profile was found and recorded.</param>
    internal static string ChooseTransmitAudioProfile(string picked,
        Func<IReadOnlyCollection<string>> savedNow, Func<string, bool> record, out bool stillSaved)
    {
        var saved = savedNow();
        string? found = null;
        foreach (var name in saved)
            if (string.Equals(name, picked, System.StringComparison.OrdinalIgnoreCase)) { found = name; break; }

        stillSaved = found != null;
        if (found == null)
            return saved.Count == 0
                ? Radios.Lexicon.Get("settings.profile_guest.no_presets")
                : Radios.Lexicon.Get("settings.profile_guest.why.local_profile_missing", ("preset", picked));

        record(found);
        return Radios.Lexicon.Get("settings.profile_guest.live_audio_chosen", ("preset", found));
    }

    /// <summary>
    /// The favourite row below a switch-only engine's own check item (Neural
    /// NR, FFT Auto-Notch). A favourite is kept in the app's settings and
    /// needs no radio, so this row carries no needs-a-radio marker, like every
    /// other engine's "Favourite" row; the engine's own row above carries it,
    /// once, before the tab (follow-up round 5: it read "Neural NR favourite
    /// - connect a radio", the marker said twice).
    /// </summary>
    internal static string SwitchOnlyFavouriteLabel(string name) =>
        Radios.Lexicon.Get("audio.noise_menu.engine_favourite", ("engine", name));

    /// <summary>
    /// Build one noise subject's submenu on the top-level Audio menu (Sprint
    /// 49 Track E, E8): Noise Reduction, or Noise Blankers and Notches. Ruled
    /// shape (S2 to S5, 2026-11-07 question 2): flat, four deep — Audio, the
    /// subject, the engine, its controls — the radio's engines first, then
    /// the computer's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every row calls <see cref="NoiseController"/></b>, the one rule
    /// book the noise layer and the Home expander use too, so a row and a key
    /// that do the same thing say the same thing. Nothing here decides
    /// anything: it lays out what the controller lists.
    /// </para>
    /// <para>
    /// <b>Nothing is greyed for availability</b> (#726, ruling 5): an engine
    /// this radio or computer cannot run stays listed and live, with a short
    /// marker BEFORE the tab ("Spectral NR, needs subscription") and the full
    /// reason when chosen. Rows that need a radio keep
    /// <see cref="Radios.AudioMenuLayout.MarkNeedsRadio"/>.
    /// </para>
    /// <para>
    /// <b>Speech follows the menu's close.</b> Each action runs half a second
    /// after the click, as <see cref="SpeakAfterMenuClose"/> does, so the
    /// controller's sentence is not cut off by the screen reader's own
    /// menu-closing announcement.
    /// </para>
    /// </remarks>
    private void BuildNoiseItems(IntPtr parent, DenoiseGroup group)
    {
        bool radio = Rig != null;
        string R(string text) => Radios.AudioMenuLayout.MarkNeedsRadio(text, radio);
        var noise = _window.Noise;
        // The Presets submenus below follow the store (Sprint 49 Track N2).
        FollowNoiseStores(noise);

        foreach (var e in noise.Engines(group))
        {
            string id = e.Id;
            string name = Radios.Lexicon.Get(e.LabelKey);
            string named = NoiseMarked(name, id);
            string chord = NoiseChordText(id);
            bool isRadio = e.Side == DenoiseSide.Radio;

            if (e.IsSwitchOnly)
            {
                // A plain check item, and its favourite as a second item below
                // it, since a check item has no submenu to hold one (D4).
                AddNoiseToggle(parent, R(named + chord), () => AfterMenu(n => n.Toggle(id, MenuSource)),
                    () => _window.Noise.IsOn(id), radio);
                AddNoiseToggle(parent, SwitchOnlyFavouriteLabel(name),
                    () => AfterMenu(n => n.ToggleFavourite(id, MenuSource)), () => _window.Noise.IsFavourite(id));
                continue;
            }

            var sub = AddSubmenu(parent, isRadio ? R(named) : named);
            // The engine's own switch reads its name, its state, then its
            // shortcut: "Legacy NR, Off, Ctrl+J, N, N" (S10). It read "On"
            // before the shortcut, with the state after it.
            AddNoiseToggle(sub, isRadio ? R(name + chord) : name + chord,
                () => AfterMenu(n => n.Toggle(id, MenuSource)), () => _window.Noise.IsOn(id), !isRadio || radio);

            foreach (var lever in noise.Levers(id, includeAdvanced: false))
            {
                var l = lever;
                if (l.Descriptor is { Kind: EngineSettingKind.Choice })
                {
                    // A choice lever is a single-choice sub-submenu; in CW, NNR's
                    // model lists only the CW models (the controller decides).
                    var choices = AddSubmenu(sub, noise.LeverName(l));
                    foreach (var option in noise.OptionsFor(l))
                    {
                        var o = option;
                        AddRadioChecked(choices, noise.OptionText(o),
                            () => AfterMenu(n => n.Set(l, null, o.Name, MenuSource)),
                            () => _window.Noise.ChoiceOf(l) == o.Name);
                    }
                    continue;
                }
                string leverName = noise.LeverName(l);
                AddWired(sub, isRadio ? R(Radios.Lexicon.Get("audio.noise_menu.up", ("lever", leverName))) : Radios.Lexicon.Get("audio.noise_menu.up", ("lever", leverName)),
                    () => AfterMenu(n => n.Adjust(l, +1, MenuSource)), !isRadio || radio);
                AddWired(sub, isRadio ? R(Radios.Lexicon.Get("audio.noise_menu.down", ("lever", leverName))) : Radios.Lexicon.Get("audio.noise_menu.down", ("lever", leverName)),
                    () => AfterMenu(n => n.Adjust(l, -1, MenuSource)), !isRadio || radio);
            }

            // Every surface reaches the Advanced levers (#1019 S7, ruled 2026-11-09 21:12):
            // the floor of an engine with its own reduction setting lives there, so the
            // row follows the controller's levers, not the engine's own descriptors.
            // Only for an engine in this build (repair round 5): the controller decides.
            if (!isRadio && noise.OffersAdvancedRow(id))
                AddWired(sub, Radios.Lexicon.Get("audio.noise_menu.advanced"),
                    () => _window.OpenNoiseOnHome(id, advanced: true));

            // Return to defaults is on every engine with a level (D4); on a radio
            // engine it says why it cannot act (no factory level is known).
            AddWired(sub, isRadio ? R(Radios.Lexicon.Get("audio.noise_menu.defaults")) : Radios.Lexicon.Get("audio.noise_menu.defaults"),
                () => AfterMenu(n => n.ReturnToDefaults(id, MenuSource)), !isRadio || radio);
            AddNoiseToggle(sub, Radios.Lexicon.Get("audio.noise_menu.favourite"),
                () => AfterMenu(n => n.ToggleFavourite(id, MenuSource)), () => _window.Noise.IsFavourite(id));
            BuildNoisePresetItems(AddSubmenu(sub, Radios.Lexicon.Get("audio.noise_menu.presets")), id);

            if (id == "spectral_capture")
            {
                AddWired(sub, R(Radios.Lexicon.Get("audio.noise_menu.capture") + "\tCtrl+J, Alt+Q"), () =>
                {
                    if (Rig == null) { SpeakNoRadio(); return; }
                    var p = _window.FieldsPanel?.AudioPipeline;
                    if (p == null) { SpeakAfterMenuClose(Radios.Lexicon.Get("audio.pc_pipeline.unavailable")); return; }
                    if (NoiseCaptureNarrator.IsRunning) { NoiseCaptureNarrator.Cancel(); return; }
                    var rig = Rig;
                    _window.Dispatcher.BeginInvoke(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(500);
                        NoiseCaptureNarrator.Start(rig, p, _window.CurrentAudioConfig?.SpectralSubSampleDuration ?? 3);
                    });
                }, radio);
                AddWired(sub, R(Radios.Lexicon.Get("audio.noise_menu.profiles")), () =>
                {
                    if (Rig == null) { SpeakNoRadio(); return; }
                    new Dialogs.NoiseProfilesDialog(Rig, _window.FieldsPanel?.AudioPipeline,
                        () => _window.CurrentAudioConfig, () => _window.PersistDspSettings(), _window.Noise)
                        .ShowDialog();
                }, radio);
                AddWired(sub, Radios.Lexicon.Get("audio.noise_menu.profiles_folder"), () =>
                {
                    SpeakAfterMenuClose(NoiseProfileStore.OpenFolder()
                        ? Radios.Lexicon.Get("audio.noise_profiles.folder_opened")
                        : Radios.Lexicon.Get("audio.noise_profiles.folder_open_failed"));
                });
            }
        }

        if (group == DenoiseGroup.NoiseReduction)
        {
            BuildNoisePresetItems(AddSubmenu(parent, Radios.Lexicon.Get("audio.noise_menu.presets")), null);
            // Sprint 49 Track I (#1240, ruled S2): the parametric equaliser's
            // receive side, the same rows the Transmit menu has.
            BuildEqualizerItems(AddSubmenu(parent, Radios.Lexicon.Get("audio.noise_menu.eq")), Radios.DenoiseDirection.Receive, MenuSource);
            AddWired(parent, Radios.Lexicon.Get("audio.noise_menu.settings_on_home"),
                () => _window.OpenNoiseOnHome(null, advanced: false));
        }
        else
        {
            // === Tracking notch filters: the menu door (#773, from main) ===
            // Ruled by Noel 2026-10-19, "available on the expanders and in a menu
            // (threes)". The JJ key chord and the Home DSP expander's button were
            // the first two doors; this is the third, beside the notches, and it
            // opens the same launcher so it cannot grow its own idea of what Add
            // does. Marked and greyed with no radio like the other radio rows; the
            // launcher keeps its own no-radio sentence. Placed here when Sprint 49's
            // engine list replaced the Auto Notch submenu it sat beside.
            AddWired(parent, R("Tracking Notch Filters...\tCtrl+J, Alt+N"),
                () => Dialogs.TNFLauncher.Show(Rig), radio);
            AddWired(parent, Radios.Lexicon.Get("audio.noise_menu.blanker_settings_on_home"),
                () => _window.OpenNoiseOnHome("radio_nb", advanced: false));
        }
    }

    /// <summary>The source name every menu row journals under.</summary>
    private const string MenuSource = "audio menu";

    /// <summary>
    /// A preset list: every preset holding receive noise reduction (or, for
    /// an engine, those whose main engine it is), each applying, then Save
    /// and Manage.
    /// </summary>
    private void BuildNoisePresetItems(IntPtr parent, string? engineId)
    {
        var noise = _window.Noise;
        IReadOnlyList<Radios.AudioChainPreset> presets;
        try { presets = engineId == null ? noise.NoisePresets() : noise.PresetsFor(engineId); }
        catch (Exception ex) { Tracing.TraceLine("NativeMenuBar: presets unreadable: " + ex.Message, TraceLevel.Warning); presets = Array.Empty<Radios.AudioChainPreset>(); }
        foreach (var preset in presets)
        {
            string presetName = preset.Name;
            AddWired(parent, presetName, () => AfterMenu(n => n.ApplyPreset(presetName, MenuSource)));
        }
        AddWired(parent, Radios.Lexicon.Get("audio.noise_menu.preset_save"), () => _window.ShowNoisePresetSave(fromNoise: true));
        AddWired(parent, Radios.Lexicon.Get("audio.noise_menu.preset_manage"), () => _window.ShowNoisePresetManager());
    }

    /// <summary>An engine's name with its availability marker, before any tab: "Spectral NR, needs subscription".</summary>
    private string NoiseMarked(string name, string id) => _window.Noise.MarkedName(id);

    /// <summary>The engine's JJ key chord for the accelerator column, from the noise layer's own inventory row.</summary>
    private static string NoiseChordText(string id)
    {
        foreach (var (chord, engine) in NoiseLayerKeys.EngineKeys)
        {
            if (engine != id) continue;
            var row = KeyInventory.LayerCommands(KeyInventory.NoiseLayerContext)
                .FirstOrDefault(r => Radios.LeaderChordParser.TryParseChord(r.KeyDisplay, out var k) && k == chord);
            return row == null ? "" : "\tCtrl+J, N, " + row.KeyDisplay;
        }
        return "";
    }

    /// <summary>Run a controller action after the menu has closed, so its sentence is heard (see <see cref="SpeakAfterMenuClose"/>).</summary>
    private void AfterMenu(Action<NoiseController> act)
    {
        _window.Dispatcher.BeginInvoke(async () =>
        {
            await System.Threading.Tasks.Task.Delay(500);
            act(_window.Noise);
        });
    }

    /// <summary>
    /// The Meter Tones submenu, on its own row of the top-level Audio menu.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It rode along inside DSP when #836 moved that submenu off the Slice
    /// menu. Noel, 2026-10-27 20:41: "I think it gets its own row." Meter tones
    /// are not signal processing and do not act on a slice.
    /// </para>
    /// <para>
    /// <paramref name="parent"/> IS the Meter Tones submenu: the Audio menu's
    /// layout row creates it, so the items go straight into it. Making another
    /// submenu here put every item one level down, under Audio, Meter Tones,
    /// Meter Tones (the Codex check of e93ff42b).
    /// </para>
    /// <para>
    /// Meters Panel and Speak Meters read the radio's meters, and with no radio
    /// they can only refuse, so they are greyed and marked like the Audio
    /// menu's other radio rows. Their handlers keep their own refusals. The
    /// switch, the presets and Peak Watcher are settings on this computer and
    /// stay live.
    /// </para>
    /// </remarks>
    private void BuildMeterToneItems(IntPtr parent)
    {
        bool radio = Rig != null;
        string R(string text) => Radios.AudioMenuLayout.MarkNeedsRadio(text, radio);

        // These two were ONE item until Sprint 32 Track B, and the one item was
        // wrong twice over: it claimed Ctrl+Alt+M, which is bound to meter
        // tones on or off rather than to the panel it opened (this comment
        // said Ctrl+Alt+M was no binding at all until #463 checked), and it
        // showed a checkmark for the tone state while actually opening the
        // panel. Two items now, each doing and naming one thing. MenuShortcutAgreementTests holds every shortcut here to
        // the binding it names.
        AddChecked(parent, "Meter Tones On/Off\tCtrl+J, Ctrl+T", () =>
        {
            MeterToneEngine.ToggleEnabled();
        }, () => MeterToneEngine.Enabled);

        AddWired(parent, R("Meters Panel\tCtrl+M"), () =>
        {
            _window.ToggleMetersPanel();
        }, radio);

        AddWired(parent, "Cycle Preset", () =>
        {
            MeterToneEngine.CyclePreset();
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.meter.preset",
                ("preset", MeterToneEngine.CurrentPreset)));
        });

        AddWired(parent, R("Speak Meters"), () =>
        {
            MeterToneEngine.SpeakMeters();
        }, radio);

        AddChecked(parent, "Peak Watcher", () =>
        {
            MeterToneEngine.PeakWatcherEnabled = !MeterToneEngine.PeakWatcherEnabled;
            Controls.MetersPanel.PersistPeakWatcher();
            SpeakAfterMenuClose(MeterToneEngine.PeakWatcherEnabled
                ? Radios.Lexicon.Get("audio.meter.peak_watcher_on")
                : Radios.Lexicon.Get("audio.meter.peak_watcher_off"));
        }, () => MeterToneEngine.PeakWatcherEnabled);
    }

    /// <summary>
    /// Build filter control items (shared between Classic ScreenFields and Modern Filter menu).
    /// </summary>
    private void BuildFilterItems(IntPtr parent)
    {
        if (Rig == null) return;

        const int filterStep = 50;

        // All filter operations use SetFilter() to set both edges atomically.
        // Setting FilterLow and FilterHigh separately through the command queue
        // causes a race condition: FlexLib clamps each edge against the other's
        // stale value, creating a death spiral to 0-10 Hz bandwidth.

        AddWired(parent, "Narrow Filter", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            int low = Rig.FilterLow;
            int high = Rig.FilterHigh;
            int newLow = low + filterStep;
            int newHigh = high - filterStep;
            if (newHigh - newLow >= 50)
            {
                SayFilterWrite(newLow, newHigh, (l, h) => Radios.Lexicon.Get("audio.filter.range", ("low", l), ("high", h)));
            }
            else
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_minimum"));
            }
        });
        AddWired(parent, "Widen Filter", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            var (lowMin, highMax) = GetFilterBounds();
            int low = Rig.FilterLow;
            int high = Rig.FilterHigh;
            int newLow = Math.Max(low - filterStep, lowMin);
            int newHigh = Math.Min(high + filterStep, highMax);
            if (newLow == low && newHigh == high)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_maximum"));
            }
            else
            {
                SayFilterWrite(newLow, newHigh, (l, h) => Radios.Lexicon.Get("audio.filter.range", ("low", l), ("high", h)));
            }
        });
        // #960, Codex's words: a label that begins with a modifier word
        // ("Shift Low Edge Up") is read by Windows' menu UI Automation as a
        // shortcut, so its Name came out empty. "Move" is the plain verb.
        AddWired(parent, "Move Low Edge Up", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            int newLow = Rig.FilterLow + filterStep;
            int high = Rig.FilterHigh;
            if (high - newLow >= 10)
            {
                SayFilterWrite(newLow, high, (l, h) => Radios.Lexicon.Get("audio.filter.low_edge", ("low", l)));
            }
            else
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_minimum"));
            }
        });
        AddWired(parent, "Move Low Edge Down", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            var (lowMin, _) = GetFilterBounds();
            int low = Rig.FilterLow;
            int newLow = Math.Max(low - filterStep, lowMin);
            if (newLow == low)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_beginning"));
            }
            else
            {
                SayFilterWrite(newLow, Rig.FilterHigh, (l, h) => Radios.Lexicon.Get("audio.filter.low_edge", ("low", l)));
            }
        });
        AddWired(parent, "Move High Edge Up", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            var (_, highMax) = GetFilterBounds();
            int high = Rig.FilterHigh;
            int newHigh = Math.Min(high + filterStep, highMax);
            if (newHigh == high)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_end"));
            }
            else
            {
                SayFilterWrite(Rig.FilterLow, newHigh, (l, h) => Radios.Lexicon.Get("audio.filter.high_edge", ("high", h)));
            }
        });
        AddWired(parent, "Move High Edge Down", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            int low = Rig.FilterLow;
            int newHigh = Rig.FilterHigh - filterStep;
            if (newHigh - low >= 10)
            {
                SayFilterWrite(low, newHigh, (l, h) => Radios.Lexicon.Get("audio.filter.high_edge", ("high", h)));
            }
            else
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.at_minimum"));
            }
        });

        AddWired(parent, "Read Filter", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.range",
                ("low", Rig.FilterLow), ("high", Rig.FilterHigh)));
        });

        // Filter presets submenu
        if (FilterPresets != null && Rig != null)
        {
            AddSep(parent);
            string mode = Rig.Mode ?? "USB";
            var presets = FilterPresets.GetPresetsForMode(mode);

            for (int i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                int index = i;
                // #960: the active preset is checked natively, one of a group,
                // read at the moment the menu opens. It was a literal check-mark
                // character in the label, which a screen reader speaks, and
                // which set no checked state at all.
                AddRadioChecked(parent, preset.FormatForDisplay(), () =>
                {
                    if (Rig == null) { SpeakNoRadio(); return; }
                    string currentMode = Rig.Mode ?? "USB";
                    // A row built for another mode's list never applies its
                    // preset (#960, batch 14 repair round 3): SSB's "Normal"
                    // clicked in DIGU would put the SSB filter on a data slice.
                    // The menu rebuilds on a mode or slice change; until it has,
                    // the row says so and changes nothing.
                    if (!Radios.FilterPresets.SameList(mode, currentMode))
                    {
                        Tracing.TraceLine("Filter preset row built for " + mode + " clicked in " + currentMode + "; nothing applied", TraceLevel.Info);
                        SpeakAfterMenuClose(Radios.Lexicon.Get("audio.filter.preset_list_changed"));
                        return;
                    }
                    // The preset's one announcement, as Alt with a bracket says
                    // it, from what the filter became (#747 rounds four and five).
                    var rig = Rig;   // the originating rig, from the request (round eleven)
                    rig.ApplyFilterPreset(preset, currentMode, (said, applied) => SpeakAfterMenuClose(said, stillTrue: FilterStillIs(rig, applied)));
                }, () => Rig != null && FilterPresets.RowIsActive(mode, Rig.Mode, Rig.FilterLow, Rig.FilterHigh, index));
            }
        }

        AddSep(parent);
        AddWired(parent, "Filter Calculator", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            var dialog = new Dialogs.FilterCalculatorDialog();
            if (dialog.ShowDialog() == true && dialog.ResultLow.HasValue && dialog.ResultHigh.HasValue)
            {
                Rig.SetFilter(dialog.ResultLow.Value, dialog.ResultHigh.Value);
            }
        });
    }

    /// <summary>
    /// Write the receive filter from a Filter menu item and say, after the menu
    /// closes, what it became: <paramref name="readout"/> of the edges FlexLib
    /// produced, the whole filter with ", at limit" when the mode held it back,
    /// or "Filter unchanged at ..." when nothing moved (#747 round six). The items used to say the
    /// edges they asked for, which FM refuses and other modes clamp.
    /// </summary>
    private void SayFilterWrite(int low, int high, Func<int, int, string> readout)
    {
        var rig = Rig;   // the originating rig, from the request (round eleven)
        rig?.SetFilter(low, high, applied => SpeakAfterMenuClose(Radios.FilterReadouts.Said(
            applied, readout, Radios.FilterReadouts.RangeAtLimit, Radios.ScreenReaderOutput.CurrentVerbosity),
            stillTrue: FilterStillIs(rig, applied)));
    }

    /// <summary>
    /// Build the Audio menu's items, in the one order they ever appear. Shared
    /// by the top-level Audio menu and the Slice, Audio submenu, so both get
    /// the same shape from the same place; <paramref name="host"/> says which
    /// is being built, and the only difference it makes is the top-level-only
    /// rows (the DSP submenu, #836).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The composition lives in <see cref="Radios.AudioMenuLayout"/> and the
    /// handlers live here. That split is the fix for #214. This method used to
    /// wrap seven items in <c>if (Rig != null)</c>, so the menu's SHAPE — what
    /// is first, what is fifth — changed with connection state, and a Windows
    /// menu starts a first-letter search AFTER the highlighted item. Read the
    /// layout for the full mechanism and for what this deliberately does not
    /// fix.
    /// </para>
    /// <para>
    /// Every radio-gated handler still opens with its own no-radio guard. A
    /// greyed item raises no WM_COMMAND, so from this menu those guards should
    /// now be unreachable — they stay because the guard is the cheap half of
    /// the pair, and a handler that assumes a radio because a menu promised one
    /// is exactly the assumption that stops being true.
    /// </para>
    /// </remarks>
    private void BuildAudioItems(IntPtr parent, Radios.AudioMenuHost host)
    {
        bool connected = Rig != null;

        // The host decides which rows; connection state never does. Only the
        // top-level menu carries the DSP submenu (#836).
        foreach (var entry in Radios.AudioMenuLayout.EntriesFor(host))
        {
            if (entry.Kind == Radios.AudioMenuEntryKind.Separator)
            {
                AddSep(parent);
                continue;
            }

            string label = Radios.AudioMenuLayout.LabelFor(entry, connected);
            bool enabled = connected || !entry.NeedsRadio;

            switch (entry.Id)
            {
                case "mute-slice":
                    AddChecked(parent, label, MenuMuteSlice,
                        () => Rig?.SliceMute == true, enabled);
                    break;
                case "mute-all-slices":
                    AddWired(parent, label, MenuMuteAllSlices, enabled);
                    break;
                case "release-extra-slices":
                    AddWired(parent, label, MenuReleaseExtraSlices, enabled);
                    break;
                case "pc-audio":
                    AddChecked(parent, label, MenuTogglePcAudio,
                        () => Rig?.PCAudio == true, enabled);
                    break;
                case "binaural":
                    AddChecked(parent, label, MenuToggleBinaural,
                        () => Rig?.Binaural == FlexBase.OffOnValues.on, enabled);
                    break;
                case "record-to-file":
                    AddChecked(parent, label,
                        () => _ = RecorderControls.ToggleComputerRecordAsync(Rig, SpeakRecorderAfterMenuClose),
                        () => Radios.ComputerRecorder.Current.IsRecording, enabled);
                    break;
                case "play-from-computer":
                    AddChecked(parent, label,
                        () => _ = RecorderControls.ToggleComputerPlayAsync(Rig, SpeakRecorderAfterMenuClose),
                        () => Radios.ComputerRecorder.Current.IsPlaying, enabled);
                    break;
                case "recorded-qsos":
                    AddWired(parent, label, () => Dialogs.RecordedQsosDialog.Show(Rig), enabled);
                    break;
                case "pc-audio-levels":
                    AddWired(parent, label, MenuPcAudioLevels, enabled);
                    break;
                case "on-radio-levels":
                    AddWired(parent, label, MenuOnRadioLevels, enabled);
                    break;
                case "audio-devices":
                    AddWired(parent, label, MenuAudioDevices, enabled);
                    break;
                case "earcon-scratchpad":
                    AddWired(parent, label, MenuEarconScratchpad, enabled);
                    break;
                case "audio-workshop":
                    AddWired(parent, label, MenuAudioWorkshop, enabled);
                    break;
                case "noise-active":
                    // Changes nothing: the summary every road speaks (E8).
                    AddWired(parent, label, () => AfterMenu(n => n.SpeakActive()), enabled);
                    break;
                case "noise-reduction":
                    // Sprint 49 Track E: the subject submenus' one home each.
                    BuildNoiseItems(AddSubmenu(parent, label), DenoiseGroup.NoiseReduction);
                    break;
                case "noise-blankers":
                    BuildNoiseItems(AddSubmenu(parent, label), DenoiseGroup.BlankersAndNotches);
                    break;
                case "meter-tones":
                    BuildMeterToneItems(AddSubmenu(parent, label));
                    break;
                case "check-your-audio":
                    AddWired(parent, label, () => Dialogs.CheckYourAudioDialog.ShowOrFocus(Rig), enabled);
                    break;
                default:
                    // A layout row nobody wired. Say so rather than dropping it:
                    // a silently missing row moves every position after it, which
                    // is the whole defect this menu was rebuilt to stop.
                    Tracing.TraceLine("NativeMenuBar: Audio menu entry '" + entry.Id
                        + "' has no handler", TraceLevel.Error);
                    AddNotImplemented(parent, entry.Label);
                    break;
            }
        }
    }

    private void MenuMuteSlice()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        bool newMute = !Rig.SliceMute;
        Rig.SliceMute = newMute;
        // Matches the hotkey road (KeyCommands.MuteSliceHandler), which
        // has toned on newMute since it was written. Mute All directly
        // below this has always toned too, which is what makes the
        // omission here read as an oversight rather than a decision.
        EarconPlayer.ToggleTone(newMute);
        // The slice is NAMED here, through the same two strings the hotkey
        // uses (KeyCommands.MuteSliceHandler). On a multi-slice radio "which
        // one" is the entire question the operator is asking, and a bare
        // "Muted" answers the one they did not ask. The named strings already
        // existed and only this call site reached past them, so the same
        // operation announced itself two different ways depending on which
        // door it came through (#313).
        string letter = Rig.VFOToLetter(Rig.RXVFO);
        SpeakAfterMenuClose(newMute
            ? Radios.Lexicon.Get("audio.mute.slice_muted", ("letter", letter))
            : Radios.Lexicon.Get("audio.mute.slice_unmuted", ("letter", letter)));
    }

    private void MenuMuteAllSlices()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        bool target = !Rig.AllMySlicesMuted;
        Rig.SetAllMySlicesMute(target);
        if (target) EarconPlayer.MuteAllOnTone();
        else EarconPlayer.MuteAllOffTone();
        SpeakAfterMenuClose(target
            ? Radios.Lexicon.Get("audio.mute.all_slices_muted")
            : Radios.Lexicon.Get("audio.mute.all_slices_unmuted"));
    }

    private void MenuReleaseExtraSlices()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        int before = Rig.MyNumSlices;
        if (before <= 1) { SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.only_one_active")); return; }
        bool wasSplit = Rig.IsSplit;
        if (Rig.ReleaseAllExtraSlices())
        {
            EarconPlayer.MuteAllOnTone();
            int removed = before - 1;
            string keptLetter = Rig.VFOToLetter(Rig.RXVFO);
            SpeakAfterMenuClose(SliceSentence.Released(Rig, removed == 1
                ? Radios.Lexicon.Get("settings.slice.released_extras_one",
                    ("removed", removed), ("keptLetter", keptLetter))
                : Radios.Lexicon.Get("settings.slice.released_extras_many",
                    ("removed", removed), ("keptLetter", keptLetter)), wasSplit));
        }
    }

    private void MenuTogglePcAudio()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        bool wanted = !Rig.PCAudio;
        Rig.PCAudio = wanted;
        // Threads Track (2026-08-12): remember the operator's choice
        // per radio, so remember-last can restore it on the next
        // connect. Intent, not outcome — a toggle that failed tonight
        // is still the wish worth carrying forward.
        RadioConfig.RecordPcAudioUserChoice(Rig.SelectedRadioSerial, wanted);
        // Read the radio back rather than the request. Turning PC audio
        // on can fail — no usable sound device — and the old code
        // announced the wish, not the outcome, so a failed toggle said
        // "PC audio on" while nothing played. QB Track B, 2026-08-07.
        bool actual = Rig.PCAudio;
        // Sound the outcome for the same reason the speech does. PC
        // audio can refuse to come on when no sound device is
        // configured, and a rising tone over a toggle that did not
        // happen is a confident lie.
        EarconPlayer.ToggleTone(actual);
        SpeakAfterMenuClose(
            actual ? Radios.Lexicon.Get("audio.pc_audio.on")
            : wanted ? Radios.Lexicon.Get("audio.pc_audio.could_not_start")
            : Radios.Lexicon.Get("audio.pc_audio.off"));
    }

    /// <summary>
    /// Binaural receive on or off (#537) — the radio's own stereo widening of
    /// what you hear.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It announces the WANTED state rather than reading the radio back, which
    /// is the opposite of <see cref="MenuTogglePcAudio"/> directly above and is
    /// deliberate. PC audio can refuse to come on when there is no usable sound
    /// device, so its answer has to be the outcome. Binaural is a queued write
    /// to the radio (<c>FlexBase.Binaural</c> enqueues, like every mute and
    /// level on this menu), so reading it back on the next line would report
    /// the state it was in a moment ago and announce every flip backwards. The
    /// audio layer's Ctrl+B answers the same way for the same reason.
    /// </para>
    /// <para>
    /// The words are <c>audio.binaural.on</c> / <c>audio.binaural.off</c> —
    /// the audio layer's own strings, which the Home audio expander's checkbox
    /// also speaks. One flag, three doors, one sentence.
    /// </para>
    /// </remarks>
    private void MenuToggleBinaural()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        bool wanted = Rig.Binaural != FlexBase.OffOnValues.on;
        Rig.Binaural = wanted ? FlexBase.OffOnValues.on : FlexBase.OffOnValues.off;
        EarconPlayer.ToggleTone(wanted);
        SpeakAfterMenuClose(wanted
            ? Radios.Lexicon.Get("audio.binaural.on")
            : Radios.Lexicon.Get("audio.binaural.off"));
    }

    // === Levels dialogs (Audio Arc Track A-2, 2026-08-11) ===
    // Field feedback from Noel at the radio: a menu is the wrong
    // instrument for riding a value — it dismisses after each
    // activation, so five nudges meant five trips two menus deep.
    // The up/down PAIRS (Track A's PC Audio and On-Radio submenus,
    // plus the pre-Track-A flat Audio Gain and Pan pairs, which
    // duplicated Home's Volume and Pan fields) are retired; each
    // group is now a single door into a dialog that stays open
    // while you ride its levels with Up/Down. Two doors, not one:
    // the two sides of the wire stay two surfaces on purpose.
    // Slice Volume and Pan live on as arrow fields in Home's audio
    // expander (Ctrl+Shift+U) — they are per-slice controls, not
    // levels on either side of the wire. Ctrl+J, V volume mode is
    // the fast route to all of it and is unchanged.
    private void MenuPcAudioLevels()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        new Dialogs.PcAudioLevelsDialog(Rig, _window.PersistPcOutputVolume).ShowDialog();
    }

    private void MenuOnRadioLevels()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        new Dialogs.OnRadioLevelsDialog(Rig).ShowDialog();
    }

    // Device setup — always available (no radio required).
    // Renamed 2026-08-07 (QB Track B): this is one dialog covering every
    // sound device JJ Flex uses, not the old two-modals-in-a-row radio-only
    // picker. The menu entry survives because muscle memory and the help
    // pages both point at it; only the destination changed. That is also why
    // #214 was NOT fixed by renaming it to give the menu unique first
    // letters — see AudioMenuLayout.
    private void MenuAudioDevices() => _window.AudioSetupCallback?.Invoke();

    private void MenuEarconScratchpad()
    {
        var dlg = new Dialogs.EarconScratchpadDialog();
        dlg.ShowDialog();
    }

    // The workshop is the mic-setup and monitoring surface, and the Audio menu
    // is the first place an operator looks for it (Noel 2026-08-11). It used to
    // be appended by each of the two callers after this builder ran; it is a row
    // of the Audio menu like any other and now lives in the layout with them.
    private void MenuAudioWorkshop()
        => Dialogs.AudioWorkshopDialog.ShowOrFocus(Rig, 0);

    /// <summary>
    /// The Slice menu's Mode submenu: a row for each mode, the one your slice is
    /// in checked, then Next and Previous Mode.
    /// </summary>
    private void BuildModeItems(IntPtr slice)
    {
        // Mode. The radio's own list (ModeCycle.KnownModes, the one
        // definition the cycle and the direct keys use), so the menu
        // offers DSB where the radio has it and nothing it does not;
        // with no list reported yet, FlexLib's documented set. Rebuilt
        // with the rest of the menu on connect and on a slice change.
        // A list that arrives after the last rebuild leaves these rows on
        // the documented set, so the click asks the radio's list again
        // before it writes, as SetMode does: a mode the radio has not
        // listed is refused and said so, never written.
        var modeSub = AddSubmenu(slice, "Mode");
        foreach (string modeName in Radios.ModeCycle.KnownModes(Rig?.RadioModeList))
        {
            string m = modeName;
            var command = ModeCommand(m);
            string accel = command.HasValue ? ModeShortcut(_window.KeyCommandsRef, command.Value) : "";
            // Marked, so the menu can answer "what mode am I in?" (#311).
            // It went in through AddWired for eighteen sprints, which takes
            // no state getter — so no mode row could ever carry MF_CHECKED
            // and a screen reader had nothing to announce. The operator had
            // to leave the menu to find out, then come back.
            // In words, as every announcement says it (#942): "Digital USB", not "DIGU".
            AddRadioChecked(modeSub, Radios.ModeWords.Spoken(m) + accel, () => ChooseModeFromMenu(m),
                // The slice you are on, as the mode layer's Space reads it: with no slice, no row is checked (#1568).
                () => string.Equals(Rig?.ReceiveSliceMode, m, StringComparison.OrdinalIgnoreCase));
            if (command.HasValue)
                _modeShortcuts.Add((modeSub, _checkItems[^1].id, Radios.ModeWords.Spoken(m), command.Value));
        }
        AddSep(modeSub);
        // Asked for at the click; said once the menu has closed (#1117, repair round 1).
        AddWired(modeSub, "Next Mode", () => CycleModeFromMenu(1));
        _modeShortcuts.Add((modeSub, _nextId - 1, "Next Mode", CommandValues.ModeNext));
        AddWired(modeSub, "Previous Mode", () => CycleModeFromMenu(-1));
        _modeShortcuts.Add((modeSub, _nextId - 1, "Previous Mode", CommandValues.ModePrev));
    }

    /// <summary>
    /// Slice, Recorder (#787): a record row and a play row for EACH of our
    /// slices, so a slice you are not listening to can be recorded from the
    /// menu as well as from Home (Noel, 2026-10-21 11:00). Checked rows, so the
    /// popup rewrites each one with ": On" or ": Off" when it opens and the
    /// state is read from the recorder at that moment, not when the menu was
    /// built. No accelerator column, for the reason AudioMenuLayout gives: a
    /// key hint would put ": On" inside the keystroke. Every row goes through
    /// <see cref="RecorderControls"/>, the same door the keys and Home use.
    /// </summary>
    private void BuildSliceRecorderItems(IntPtr parent)
    {
        if (Rig == null) return;
        for (int i = 0; i < Math.Min(Rig.MyNumSlices, 8); i++)
        {
            string letter = Rig.VFOToLetter(i);
            if (string.IsNullOrEmpty(letter)) continue;
            var target = Radios.SliceRecorderTarget.Letter(letter[0]);
            AddChecked(parent, $"Record Slice {letter}",
                () => _ = RecorderControls.ToggleSliceRecordAsync(Rig, target, SpeakRecorderAfterMenuClose),
                () => Rig?.IsSliceRecording(target) == true);
            _recorderMenuLabels[_nextId - 1] = () => $"Record Slice {letter}";
            AddChecked(parent, $"Play Slice {letter} Recording",
                () => _ = RecorderControls.ToggleSlicePlayAsync(Rig, target, SpeakRecorderAfterMenuClose),
                () => Rig?.IsSlicePlaying(target) == true);
            _recorderMenuLabels[_nextId - 1] = () => $"Play Slice {letter}, {RecorderControls.RecordingSummary(Rig, target)}";
        }
    }

    /// <summary>
    /// A recorder outcome, spoken once the menu has closed — the same 500 ms
    /// wait <see cref="SpeakAfterMenuClose"/> gives NVDA, but keeping the
    /// outcome's subject and its refusal tone.
    /// </summary>
    private void SpeakRecorderAfterMenuClose(Radios.RecorderOutcome outcome)
    {
        _window.Dispatcher.BeginInvoke(async () =>
        {
            await System.Threading.Tasks.Task.Delay(500);
            RecorderControls.Speak(outcome);
        });
    }

    /// <summary>
    /// Build slice management items (Create/Release Slice).
    /// Sprint 22 Phase 7.
    /// </summary>
    private void BuildSliceItems(IntPtr parent)
    {
        if (Rig == null) return;

        AddWired(parent, "Create Slice", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            int countBefore = Rig.MyNumSlices;
            if (Rig.NewSlice())
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.created",
                    ("count", countBefore + 1)));
            else
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.maximum_reached"));
        });

        AddWired(parent, "Release Slice", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            int numSlices = Rig.MyNumSlices;
            if (numSlices <= 1)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.cannot_release_only"));
                return;
            }
            int toRemove = numSlices - 1;
            var rig = Rig;
            string letter = rig.VFOToLetter(toRemove);
            // The last slice may be the active one: the same hold as Release
            // Active Slice (#1123, slice-mode round).
            var noiseAnswer = _window.Noise.HoldModeAnswer();
            // #1177 (rulings repair 1): the radio refuses to release the active
            // or the transmit slice, so move them off it first, exactly as
            // Release Active Slice does; until now this row only said it failed.
            bool wasSplit = rig.IsSplit;
            MoveOffBeforeRelease(rig, toRemove);
            SaySliceAfterMenuClose(rig.RemoveSlice(toRemove)
                ? SliceSentence.Released(rig, Radios.Lexicon.Get("settings.slice.released", ("letter", letter), ("count", numSlices - 1)), wasSplit)
                : Radios.Lexicon.Get("settings.slice.release_failed"), rig, noiseAnswer);
        });
    }

    /// <summary>
    /// #1177: before releasing <paramref name="toRemove"/>, move the transmit and
    /// then the active slice off it (<see cref="SliceReleasePlan"/>), the
    /// order Release Active Slice has always used.
    /// </summary>
    private static void MoveOffBeforeRelease(Radios.FlexBase rig, int toRemove)
    {
        var plan = SliceReleasePlan.Before(toRemove, rig.MyNumSlices, rig.RXVFO, rig.TXVFO, rig.CanTransmit);
        if (plan is not var (active, transmit)) return;
        if (rig.CanTransmit && transmit != rig.TXVFO) rig.TXVFO = transmit;
        if (active != rig.RXVFO) rig.RXVFO = active;
    }

    /// <summary>
    /// Build RX/TX antenna selection submenus. Dynamic — reads antenna lists from the radio.
    /// Sprint 22 Phase 6. QB Track I split the two halves into their own
    /// builders so the TX Antenna submenu can also live under Transmit
    /// (next to Power, where the XVTR/power relationship is taught) —
    /// these submenus existed for four sprints without the app's own
    /// author ever finding them, so they get a second door and mnemonics.
    /// </summary>
    private void BuildAntennaSelectItems(IntPtr parent)
    {
        BuildRxAntennaSubmenu(parent);
        BuildTxAntennaSubmenu(parent);
    }

    /// <summary>RX antenna selection submenu — checkmark on the current choice.</summary>
    private void BuildRxAntennaSubmenu(IntPtr parent)
    {
        if (Rig == null) return;

        var rxSub = AddSubmenu(parent, "&RX Antenna");
        foreach (var ant in Rig.RXAntennaList)
        {
            var antName = ant; // capture for closure
            AddChecked(rxSub, antName, () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                Rig.RXAntennaName = antName;
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.antenna.rx_selected", ("antName", antName)));
            }, () => string.Equals(Rig?.RXAntennaName, antName, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// TX antenna selection submenu — checkmark on the current choice.
    /// Selecting the transverter port announces the power-semantics change:
    /// that's the moment the operator needs to learn that drive is now dBm.
    /// </summary>
    private void BuildTxAntennaSubmenu(IntPtr parent)
    {
        if (Rig == null) return;

        var txSub = AddSubmenu(parent, "&TX Antenna");
        foreach (var ant in Rig.TXAntennaList)
        {
            var antName = ant;
            AddChecked(txSub, antName, () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                if (Rig.OperatorWriteRefusedByCheck(() => Rig.TXAntennaName = antName))
                {
                    // #1444 repair round eight: refused while an Audio Check holds the transmitter; the refusal, not a confirmation, is said after the menu closes.
                    SpeakAfterMenuClose(Radios.Lexicon.Get("audio.tune.not_during_check"));
                    return;
                }
                if (string.Equals(antName, "XVTR", StringComparison.OrdinalIgnoreCase))
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.antenna.tx_xvtr"));
                else
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.antenna.tx_selected", ("antName", antName)));
            }, () => string.Equals(Rig?.TXAntennaName, antName, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Build ATU (Antenna Tuner) control items.
    /// </summary>
    private void BuildATUItems(IntPtr parent)
    {
        if (Rig == null) return;

        // #1136, ruled by Noel 2026-11-18 (J3): ATU on is automatic, off is
        // bypassed (the manual type, for an outside tuner), and "none" is gone.
        // Both items read on as automatic, so either can switch back, and both
        // say what the type reads after the change: while the tuner latch is
        // set the setter keeps the old type without a word (FlexBase.SetAtuAutomatic).
        AddChecked(parent, "ATU On/Off", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            bool turnOn = !FlexBase.AtuSwitchReadsOn(Rig.FlexTunerType);
            string? refusal = Rig.SetAtuAutomatic(turnOn);
            if (refusal != null)
            {
                EarconPlayer.LeaderInvalidTone();
                SpeakAfterMenuClose(refusal, subject: Radios.Speech.SpeechSubject.TuneAlreadyTuning);
                return;
            }
            EarconPlayer.ToggleTone(turnOn);
            SpeakAfterMenuClose(turnOn
                ? Radios.Lexicon.Get("settings.atu.turned_on")
                : Radios.Lexicon.Get("settings.atu.turned_off"));
        }, () => Rig != null && FlexBase.AtuSwitchReadsOn(Rig.FlexTunerType));

        AddWired(parent, "ATU Mode", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            // Two states: automatic and bypassed.
            bool toAutomatic = !FlexBase.AtuSwitchReadsOn(Rig.FlexTunerType);
            string? refusal = Rig.SetAtuAutomatic(toAutomatic);
            if (refusal != null)
            {
                EarconPlayer.LeaderInvalidTone();
                SpeakAfterMenuClose(refusal, subject: Radios.Speech.SpeechSubject.TuneAlreadyTuning);
                return;
            }
            SpeakAfterMenuClose(Radios.Lexicon.Get(toAutomatic
                ? "settings.atu.mode_automatic"
                : "settings.atu.mode_bypassed"));
        });

        AddWired(parent, "ATU Memories", () =>
        {
            // Sprint 48 Track D (#700): until now this opened the FREQUENCY
            // Memories dialog - the wrong dialog, found while the command route
            // to the right one turned out to be dead as well. The ATU dialog is
            // reached through FlexBase.AntennaTunerMemories, which MainWindow
            // now wires. HasATU is the condition under which FlexBase grants the
            // ATMems capability the command route is gated on.
            var rig = Rig;
            if (rig != null && rig.HasATU)
                rig.AntennaTunerMemories();
            else
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.atu.memories_unavailable"));
        });
    }

    /// <summary>
    /// Build diversity items with proper feature gating.
    ///
    /// <para>Sprint 30 Track A — always builds SOMETHING. The caller used to
    /// skip this whole method on a 1-SCU radio, so an operator on a 6400 or an
    /// 8400 met a menu with no diversity in it at all and no way to find out
    /// why. "Missing" and "not for this radio" feel identical from the
    /// keyboard, and only one of them is true. Disabled-with-a-reason is the
    /// house pattern (CLAUDE.md accessibility guidance) and it is what the
    /// Feature Availability tab has always done in text.</para>
    /// </summary>
    private void BuildDiversityItems(IntPtr parent)
    {
        if (Rig == null) return;

        if (Rig.DiversityReady)
        {
            AddChecked(parent, "Toggle Diversity", () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                bool target = Rig.ToggleDiversity();
                EarconPlayer.ToggleTone(target);
                SpeakAfterMenuClose(target
                    ? Radios.Lexicon.Get("settings.diversity.on")
                    : Radios.Lexicon.Get("settings.diversity.off"));
            }, () => Rig?.DiversityOn == true);
            return;
        }

        // DiversityGateMessage is only empty when every gate passes, which is
        // the DiversityReady branch above — so the fallback text is defence,
        // not an expected path. Never leave the item wordless either way.
        AddWired(parent, "Diversity unavailable", () =>
            SpeakAfterMenuClose(
                NonEmpty(Rig?.DiversityGateMessage)
                ?? Radios.Lexicon.Get("settings.diversity.unavailable_fallback")));
    }

    /// <summary>Trim-to-null helper for gate messages, so an empty string from
    /// a radio that has not answered yet never becomes a wordless menu item.</summary>
    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>
    /// Why the advanced noise-reduction family (RNN, NRS, NRF) cannot be
    /// offered on this radio, or null when it can.
    ///
    /// <para>The ladder is deliberately asymmetric about what it does NOT
    /// know. Hardware is a fact we hold locally, so "your model does not have
    /// the DSP for it" is safe to state. A licence we have never been told
    /// about is not evidence of anything — the radio may simply not have sent
    /// its feature list yet — so an unreported licence leaves the controls in
    /// place rather than declaring a subscribed feature missing. Only a
    /// licence the radio positively reported as disabled produces a
    /// subscription message. The ladder owns that wording.</para>
    /// </summary>
    private string? AdvancedNrGateMessage()
    {
        var rig = Rig;
        if (rig == null) return "No radio connected.";

        // THE LADDER MOVED, AND THIS IS NOW A READER OF IT (#726).
        //
        // Being private here is precisely why a second surface could not reuse
        // it: the key layer needed the same answer, could not reach this, and
        // wrote a worse one three lines wide that tested the model string and
        // never the licence (#725). The ladder — and the two paragraphs of
        // prose that used to live in this method, byte for byte — are now in
        // FlexBase.Capabilities.cs, where every road can reach them.
        //
        // The asymmetry this method documented is preserved there and is worth
        // restating: hardware is a fact we hold locally, so "your model does
        // not have the DSP for it" is safe to state. A licence we have never
        // been told about is not evidence of anything, so an unreported licence
        // leaves the controls in place rather than declaring a subscribed
        // feature missing. Only a positively-reported disabled licence produces
        // a subscription message.
        return rig.CapabilityWriteRefusal(
            Radios.RadioCapability.NoiseReductionNeural, Radios.FlexBase.CapabilityWording.Long);
    }

    /// <summary>
    /// Build the ESC (Enhanced Signal Clarity) entry.
    ///
    /// <para>Sprint 31 Track R. ESC had no menu item anywhere, on any radio,
    /// regardless of licence or hardware — it appeared only as one line of
    /// prose in Tools ▸ Feature Availability. The investigation the task asked
    /// for found something better than a missing feature: EscDialog has existed
    /// complete since Sprint 9 Track B, with its enable toggle, phase slider,
    /// 90 and 180 degree presets, gain slider and status line all built and
    /// working, and NOTHING has ever constructed it. Same shape as the Saved
    /// Diagnostic Logs browser found this month — built, then never given a
    /// door — and the same answer: give it a door.</para>
    ///
    /// <para>Until now the Feature Availability report could tell an operator
    /// "ESC: disabled" about a control the application provided no way on earth
    /// to enable. That is the sharpest form of the silent absence this task
    /// exists to close.</para>
    /// </summary>
    private void BuildEscItems(IntPtr parent)
    {
        if (Rig == null) return;

        string? gate = EscGateMessage();
        if (gate != null)
        {
            AddWired(parent, EscUnavailableLabelPendingNoel(), () =>
                SpeakAfterMenuClose(EscGateMessage()
                    ?? Radios.Lexicon.Get("settings.esc.available_reopen")));
            return;
        }

        AddWired(parent, "Enhanced Signal Clarity", ShowEscDialog);
    }

    /// <summary>
    /// #752/#751 label seam. Noel has not chosen whether the disabled ESC row
    /// names a tier, so each reason deliberately keeps today's label for now.
    /// </summary>
    private string EscUnavailableLabelPendingNoel()
    {
        // PLACEHOLDER #720 for plus, ea, license_file, built_in and unknown.
        _ = Rig?.CapabilityLicenceReasonCode(Radios.RadioCapability.Esc);
        return "Enhanced Signal Clarity unavailable";
    }

    /// <summary>
    /// Why ESC cannot be offered, or null when it can.
    ///
    /// <para>ESC shares the diversity licence (LicenseFeatDivEsc) and rides on
    /// the diversity pair, so its gates are diversity's gates — which means
    /// DiversityGateMessage already encodes exactly the asymmetry this needs,
    /// including "licence status pending" for a licence never reported. Reusing
    /// it rather than writing a second ladder means the two can never drift
    /// into disagreeing about the same radio.</para>
    ///
    /// <para>Note what is deliberately NOT a gate here: diversity being
    /// currently switched OFF. The dialog opens and explains that, because
    /// "turn diversity on first" is an instruction the operator can act on,
    /// while a menu item that vanishes is not.</para>
    /// </summary>
    private string? EscGateMessage()
    {
        var rig = Rig;
        if (rig == null) return "No radio connected.";
        if (rig.EscReady) return null;

        // ESC HAS ITS OWN LADDER NOW (#745). This asked rig.DiversityReady
        // until 2026-10-18, on the reasoning in the doc comment above -- that
        // sharing one ladder stopped the two drifting into disagreement. They
        // must disagree: verified at the radio, diversity runs with div_esc
        // disabled and ESC does not. Sharing the ladder would have stripped
        // ESC's licence gate the moment diversity's was removed.
        //
        // The prefix stays because it is still true, and is now honest rather
        // than merely reassuring: ESC does need everything diversity needs,
        // AND a licence on top.
        return NonEmpty(rig.EscGateMessage)
            ?? "Enhanced Signal Clarity is not available on this radio right now.";
    }

    /// <summary>
    /// Open the ESC dialog, wiring its delegates to the live rig.
    /// </summary>
    private void ShowEscDialog()
    {
        var rig = Rig;
        if (rig == null) { SpeakNoRadio(); return; }

        // Sprint 48 Track D (#700's neighbour): the dialog had asked for a
        // refresh callback since Sprint 9 and nothing wired one, so while it
        // was open a slice change, a mode change or an ESC change from another
        // client left it showing stale values. The dialog marshals to its own
        // dispatcher inside the callback.
        Action? refresh = null;
        Action<string>? refreshOnMode = null;

        var dialog = new Dialogs.EscDialog
        {
            Owner = System.Windows.Window.GetWindow(_window),
            GetEscEnabled = () => rig.EscEnabled,
            SetEscEnabled = v => rig.EscEnabled = v,
            GetPhaseShift = () => rig.EscPhaseShift,
            SetPhaseShift = v => rig.EscPhaseShift = v,
            GetEscGain = () => rig.EscGain,
            SetEscGain = v => rig.EscGain = v,
            HasActiveSlice = () => rig.HasActiveSlice,
            IsEscReady = () => rig.EscReady,
            IsDiversityOn = () => rig.DiversityOn,
            GetEscGateMessage = () => NonEmpty(rig.EscGateMessage),
            RegisterRefreshCallback = callback =>
            {
                refresh = callback;
                refreshOnMode = _ => callback();
                rig.SliceCountChanged += refresh;
                rig.EscStateChanged += refresh;
                rig.ModeChanged += refreshOnMode;
            },
            UnregisterRefreshCallback = () =>
            {
                if (refresh != null)
                {
                    rig.SliceCountChanged -= refresh;
                    rig.EscStateChanged -= refresh;
                }
                if (refreshOnMode != null) rig.ModeChanged -= refreshOnMode;
                refresh = null;
                refreshOnMode = null;
            },
        };
        dialog.ShowDialog();

        // Through FocusHome, the funnel that is correct with no radio — the
        // rig can go away while a dialog is open, and the frequency display is
        // collapsed behind the rescue page when it does.
        _window.FocusHome();
    }

    /// <summary>
    /// Why the antenna tuner cannot be offered on this radio, or null when it
    /// can.
    ///
    /// <para>ATU is a HARDWARE gate rather than a licence gate, which is why
    /// Track A left it — but the asymmetry AdvancedNrGateMessage encodes still
    /// governs the wording, and it bites harder here than it looks. FlexLib's
    /// ATUPresent and ATUEnabled are plain bools that start false, so "the
    /// radio said no tuner" and "the radio has not said anything yet" are the
    /// SAME value. We therefore never assert that the radio has no tuner. What
    /// we can say truthfully in every case is that it has not reported one, and
    /// then name the likeliest reason without claiming it about this
    /// radio.</para>
    ///
    /// <para>The one genuinely distinguishable case gets its own rung: a tuner
    /// the radio reported as fitted but not allowed. Both halves of that came
    /// from the radio, so stating it claims nothing we were not told.</para>
    /// </summary>
    private string? AtuGateMessage()
    {
        var rig = Rig;
        if (rig == null) return "No radio connected.";

        if (rig.HasATU) return null;

        if (rig.ATUHardwarePresent)
        {
            return "Your radio reports that it has an antenna tuner fitted, but that the tuner "
                 + "is not currently allowed to be used. Nothing on this computer can change "
                 + "that — it is set on the radio itself.";
        }

        return "This radio has not reported an antenna tuner, so the tuner controls and ATU "
             + "Tune are not offered. On some models the tuner is an optional part that may "
             + "never have been fitted. Tuning your antenna is then a job for an external "
             + "tuner, and Tools, Feature Availability lists what this radio did report.";
    }

    /// <summary>
    /// Build receiver controls (AGC, Squelch, RF Gain) — shared between menus.
    /// </summary>
    private void BuildReceiverItems(IntPtr parent)
    {
        if (Rig == null) return;

        AddWired(parent, "AGC Mode", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            // Cycle: Off → Slow → Medium → Fast → Off
            var mode = Rig.AGCSpeed;
            var newMode = mode switch
            {
                AGCMode.Off => AGCMode.Slow,
                AGCMode.Slow => AGCMode.Medium,
                AGCMode.Medium => AGCMode.Fast,
                AGCMode.Fast => AGCMode.Off,
                _ => AGCMode.Medium
            };
            Rig.AGCSpeed = newMode;
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.agc.mode", ("newMode", newMode)));
        });

        // #888: these step the one AGC field, so with AGC off they move the
        // off gain and say so; otherwise the threshold, as always. Named
        // "AGC Level", true in both modes (Noel, 2026-11-06, J18; they were
        // "AGC Threshold Up" and "Down").
        AddWired(parent, "AGC Level Up", () => AdjustAgcField(FlexBase.AGCThresholdIncrement));
        AddWired(parent, "AGC Level Down", () => AdjustAgcField(-FlexBase.AGCThresholdIncrement));

        AddSep(parent);

        AddChecked(parent, "Squelch On/Off", () =>
            ToggleDSP("Squelch", () => Rig.Squelch, v => Rig.Squelch = v),
            () => Rig?.Squelch == FlexBase.OffOnValues.on);
        AddWired(parent, "Squelch Level Up", () =>
            AdjustValue("Squelch", () => Rig.SquelchLevel, v => Rig.SquelchLevel = v,
                FlexBase.SquelchLevelIncrement, FlexBase.SquelchLevelMin, FlexBase.SquelchLevelMax));
        AddWired(parent, "Squelch Level Down", () =>
            AdjustValue("Squelch", () => Rig.SquelchLevel, v => Rig.SquelchLevel = v,
                -FlexBase.SquelchLevelIncrement, FlexBase.SquelchLevelMin, FlexBase.SquelchLevelMax));

        AddSep(parent);

        AddWired(parent, "RF Gain Up", () => AdjustRfGain(up: true));
        AddWired(parent, "RF Gain Down", () => AdjustRfGain(up: false));
    }

    /// <summary>
    /// RF Gain Up and Down. They already stepped 0 and 20 correctly on a radio
    /// that offers only those two (#889); what changes is the answer, which
    /// uses Home's RF preamp words there ("RF preamp on, 20 dB") instead of a
    /// bare number. Anything with a real range is answered as before.
    /// </summary>
    private void AdjustRfGain(bool up)
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        // One report, and the panadapter it belongs to, for both the decision
        // and the write (repair round 2).
        var report = Rig.ActiveRFGainReport;
        // #1291: a panadapter that has not reported its range would be stepped
        // by the defaults, which the radio may refuse (the 8600 said 18 while
        // holding 8). Ask for the range, step nothing, and say so.
        if (report.Pan != null && !Rig.HasRFGainReport(report.Pan))
        {
            Rig.RequestRFGainRange(report.Pan, "RF Gain " + (up ? "Up" : "Down") + " before a report");
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.fields.rf_gain_range_asked"));
            return;
        }
        if (FlexBase.IsPreampSwitch(report, out int onDb))
        {
            int value = up ? onDb : 0;
            Rig.SetRFGain(report.Pan, value);
            SpeakAfterMenuClose(value != 0
                ? Radios.Lexicon.Get("audio.fields.rf_preamp_on", ("db", onDb))
                : Radios.Lexicon.Get("audio.fields.rf_preamp_off"));
            return;
        }
        // The active panadapter's range, and its own value and write (repair rounds 1 and 2).
        AdjustValue("RF Gain", () => report.Pan?.RFGain ?? 0, v => Rig.SetRFGain(report.Pan, v),
            up ? report.Step : -report.Step, report.Min, report.Max);
    }

    /// <summary>
    /// QB Track I — build the Transmit submenu contents. ONE builder, two
    /// doors: Radio → Transmit (Alt+R, T — the addressable path Noel asked
    /// for) and Slice → Transmission both call this, so the two submenus can
    /// never drift apart. Covers the full ScreenFields Transmission expander
    /// (menu-parity audit finding class a: power had NO menu path anywhere).
    /// Explicit &amp; mnemonics are deliberate here — native Win32 menus render
    /// them as underlined access keys and NVDA reads them cleanly (the old
    /// "no ampersands" guideline was about WinForms MenuStrip labels).
    /// </summary>
    private void BuildTransmitItems(IntPtr parent)
    {
        if (Rig == null)
        {
            AddWired(parent, "Connect a radio first", SpeakNoRadio);
            // Transmit noise reduction and the gate are held with no radio
            // (#1077, settings are intents), so their rows are here too
            // (Sprint 49 Track H2).
            AddSep(parent);
            BuildTransmitNoiseItems(parent);
            return;
        }

        if (Rig.FullDuplexAvailable == true)
            AddChecked(parent, Radios.Lexicon.Get("audio.full_duplex.label") + "\tCtrl+J, Ctrl+X",
                () =>
                {
                    // From the MENU the hold's refusal is said after the menu
                    // closes (#486, #1022): spoken at once, the return to Home
                    // cut it at word 0. The hold itself is asked, without
                    // speaking (#1043 F5): its own trace and sentence, one
                    // source with GuardRefuses, and nothing said while this
                    // radio's speech is suppressed. Ctrl+J, Ctrl+X keeps its own
                    // path, which is heard.
                    string? held = Rig?.HoldRefusalToSay("settings.guard.action.full_duplex");
                    if (held != null)
                    {
                        Tracing.TraceLine("Full duplex menu: the hold's refusal is said after the menu closes", TraceLevel.Info);
                        if (held.Length > 0) SpeakAfterMenuClose(held, Radios.VerbosityLevel.Critical);
                        return;
                    }
                    _ = FullDuplexControl.ToggleAsync(Rig);
                }, () => Rig?.FullDuplexEnabled == true);
        else AddWired(parent, Radios.Lexicon.Get("audio.full_duplex.not_reported"),
                () => SpeakAfterMenuClose(Radios.Lexicon.Get("audio.full_duplex.not_reported")));

        // --- Power cluster ---
        AddWired(parent, "&Power...", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            var dlg = new Dialogs.PowerDialog(Rig);
            dlg.ShowDialog();
        });
        AddChecked(parent, "Tune &Carrier\tCtrl+Shift+T", () =>
            {
                // Asked here too, so its sentence can wait for the menu to close (#859).
                // A tune of ours asked or up, a stranded key included (#1452), is a
                // Stop, which no power reading refuses. Another station's tune is
                // not ours (#1455 repair round 2): the item reads unchecked over
                // it, and a press is refused there (J4, open).
                // An Audio Check holding the transmitter first, ahead of J4 (the
                // merge of #1452 into Sprint 49): its refusal is the true reason.
                if (Rig?.TuneAskedOrUp == false && ZeroPowerDoors.RefuseCheckHoldsTransmitter(Rig, "the tune menu", afterMenu: true)) return;
                if (Rig?.TuneAskedOrUp == false && (ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(Rig, "the tune menu", afterMenu: true)
                    || ZeroPowerDoors.RefuseTunePress(Rig, "the tune menu", afterMenu: true))) return;
                _window.ToggleTuneCarrier();
            },
            () => Rig?.TuneAskedOrUp == true);

        AddSep(parent);

        // --- Antenna (the XVTR/power relationship lives here) ---
        BuildTxAntennaSubmenu(parent);

        AddSep(parent);

        // --- Voice chain ---
        AddChecked(parent, "&VOX On/Off", () =>
        {
            // No callsign, no VOX (#335, J8), and in CW no break-in (J4): asked
            // before ToggleDSP writes and announces "VOX on" (and before the
            // setter's tone refusal: the callsign refusal comes first), and
            // said after the menu closes. Turning VOX off is never asked.
            if (Rig != null && Rig.Vox == FlexBase.OffOnValues.off
                && ZeroPowerDoors.RefuseVoxOn(Rig, "the VOX menu", afterMenu: true)) return;
            ToggleDSP("VOX", () => Rig.Vox, v => Rig.Vox = v);
        },
            () => Rig?.Vox == FlexBase.OffOnValues.on);
        AddWired(parent, "Mic Gain &Up", () =>
            AdjustValue("Mic Gain", () => Rig.MicGain, v => Rig.MicGain = v, 5, 0, 100));
        AddWired(parent, "Mic Gain &Down", () =>
            AdjustValue("Mic Gain", () => Rig.MicGain, v => Rig.MicGain = v, -5, 0, 100));
        AddChecked(parent, "Mic &Boost (+20 dB)", () =>
            ToggleDSP("Mic Boost", () => Rig.MicBoost, v => Rig.MicBoost = v),
            () => Rig?.MicBoost == FlexBase.OffOnValues.on);
        AddChecked(parent, "Mic Bias (low-voltage electret mic power — not 48-volt phantom)", () =>
            ToggleDSP("Mic Bias", () => Rig.MicBias, v => Rig.MicBias = v),
            () => Rig?.MicBias == FlexBase.OffOnValues.on);
        AddChecked(parent, "Co&mpander", () =>
            ToggleDSP("Compander", () => Rig.Compander, v => Rig.Compander = v),
            () => Rig?.Compander == FlexBase.OffOnValues.on);
        AddWired(parent, "Compander Level Up", () =>
            AdjustValue("Compander Level", () => Rig.CompanderLevel, v => Rig.CompanderLevel = v, 5, 0, 100));
        AddWired(parent, "Compander Level Down", () =>
            AdjustValue("Compander Level", () => Rig.CompanderLevel, v => Rig.CompanderLevel = v, -5, 0, 100));
        AddChecked(parent, "&Speech Processor", () =>
            ToggleDSP("Speech Processor", () => Rig.ProcessorOn, v => Rig.ProcessorOn = v),
            () => Rig?.ProcessorOn == FlexBase.OffOnValues.on);
        AddWired(parent, "Processor Mode", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            // Cycle: Normal → DX → DX+ → Normal
            var next = (FlexBase.ProcessorSettings)(((int)Rig.ProcessorSetting + 1) % 3);
            Rig.ProcessorSetting = next;
            string label = next switch
            {
                FlexBase.ProcessorSettings.DX => Radios.Lexicon.Get("audio.processor.name_dx"),
                FlexBase.ProcessorSettings.DXX => Radios.Lexicon.Get("audio.processor.name_dx_plus"),
                _ => Radios.Lexicon.Get("audio.processor.name_normal")
            };
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.processor.mode", ("label", label)));
        });

        AddSep(parent);

        // --- Monitor ---
        // Mnemonic O — "&TX Antenna" above owns T in this menu.
        AddChecked(parent, "TX M&onitor", () =>
            ToggleDSP("TX Monitor", () => Rig.Monitor, v => Rig.Monitor = v),
            () => Rig?.Monitor == FlexBase.OffOnValues.on);
        AddWired(parent, "Monitor Level Up", () =>
            AdjustValue("Monitor Level", () => Rig.SBMonitorLevel, v => Rig.SBMonitorLevel = v, 5, 0, 100));
        AddWired(parent, "Monitor Level Down", () =>
            AdjustValue("Monitor Level", () => Rig.SBMonitorLevel, v => Rig.SBMonitorLevel = v, -5, 0, 100));

        // --- TX filter ---
        var txFilterSub = AddSubmenu(parent, "TX &Filter");
        // #747 round seven: each says what FlexLib set, after the write.
        AddWired(txFilterSub, "Low Edge Up", () => SayTxFilterWrite(lowEdge: true, TxFilterStep()));
        AddWired(txFilterSub, "Low Edge Down", () => SayTxFilterWrite(lowEdge: true, -TxFilterStep()));
        AddWired(txFilterSub, "High Edge Up", () => SayTxFilterWrite(lowEdge: false, TxFilterStep()));
        AddWired(txFilterSub, "High Edge Down", () => SayTxFilterWrite(lowEdge: false, -TxFilterStep()));
        AddWired(txFilterSub, "Read TX Filter", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.tx_filter.range",
                ("low", Rig.TXFilterLow), ("high", Rig.TXFilterHigh)));
        });

        // --- Transmit noise reduction and the gate (Sprint 49 Track H2) ---
        // After the TX filter and before Dummy Load Mode, design part seven.
        BuildTransmitNoiseItems(parent);

        AddSep(parent);

        // --- Safety ---
        AddChecked(parent, "Dummy &Load Mode", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            // Stays in the menu and says why (#859): a radio that cannot run at
            // zero cannot use this mode, and the setter refuses it anyway.
            // Turning it OFF is always the way out.
            if (!Rig.DummyLoadMode && Radios.RadioPowerFloor.Applies(Rig.RadioModel))
            {
                EarconPlayer.LeaderInvalidTone();
                SpeakAfterMenuClose(Radios.RadioPowerFloor.DummyLoadUnavailable);
                return;
            }
            // The operator's own command, carried out by the app (#571, Opus
            // N1 and R1): the setter zeroes the power under the app scope so
            // the receipt stays quiet, and THIS scope says the change is still
            // the operator's, so the hold after a reflected-power cut lifts on
            // it. The Audio Check sets the same property without this scope,
            // and its engage must not lift the hold.
            bool refusedByCheck;
            using (Rig.OperatorChoseThisChange())
                refusedByCheck = Rig.OperatorWriteRefusedByCheck(() => Rig.DummyLoadMode = !Rig.DummyLoadMode);
            if (refusedByCheck)
            {
                // #1444 repair round eight: refused while an Audio Check holds the transmitter; the refusal, not a confirmation, is said after the menu closes.
                EarconPlayer.LeaderInvalidTone();
                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.tune.not_during_check"));
                return;
            }
            EarconPlayer.ToggleTone(Rig.DummyLoadMode);
            if (Rig.DummyLoadMode)
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.dummy_load.on"));
            else
                // Only that the mode is off (junk box batch 34 lane B, round 9): the
                // power read here is the one the mode held, because the put-back
                // has only been queued, and what it comes to under the ceiling is
                // the transmit hold's own sentences.
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.dummy_load.off"));
        },
        () => Rig?.DummyLoadMode == true);
    }

    #endregion

    #region Main Menu Bar

    private IntPtr BuildMenuBar()
    {
        var bar = CreateMenu();

        // === Radio ===
        var radio = AddPopup(bar, "&Radio");
        if (Rig != null && Rig.IsConnected)
            AddWired(radio, "Disconnect", DisconnectAndSaySo);
        else
            AddWired(radio, "Connect to Radio", () => ConnectWithConfirmation());
        AddWired(radio, "Radio Rescue", ShowRadioRescue);
        AddWired(radio, "Manage SmartLink Accounts", () => _window.ShowSmartLinkAccountManager());
        AddWired(radio, "MultiFlex Clients", () => _window.ShowMultiFlexDialog());
        AddChecked(radio, "Auto-Connect Enabled",
            () => { var msg = _window.ToggleAutoConnect(); if (msg != null) SpeakAfterMenuClose(msg); },
            () => _window.IsAutoConnectEnabled?.Invoke() ?? false);
        AddWired(radio, "Clear Auto-Connect",
            () => { var msg = _window.ClearAutoConnect(); if (msg != null) SpeakAfterMenuClose(msg); });
        // QB Track A stub audit (2026-08-07): these three were AddNotImplemented
        // leftovers from the native-menu migration whose implementations
        // already existed — wire, don't rebuild.
        AddWired(radio, "Operators", () =>
        {
            if (_window.ShowOperatorsCallback != null)
                _window.ShowOperatorsCallback();
            else
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.operators.unavailable"));
        });
        AddWired(radio, "Profiles", () => ShowManageProfilesDialog());
        // ── Profiles on This Radio (#450, #451, #499, #501) ──
        //    The Settings Radios tab is the better long-term home for the
        //    per-radio choice — that is #451's own work — but the answer needs
        //    SOMEWHERE to be given now, because the connect announcement names
        //    it and a sentence that names a place the operator cannot find is a
        //    receipt for a dead end.
        //
        //    THE GRANULARITY IS THE POINT (#501). Until now the only lever was
        //    "load ALL my profiles", which rewrites a borrowed radio's setup —
        //    so an operator who correctly declines it cannot operate at all.
        //    The middle answer, "use my transmit audio here and nothing else",
        //    is applied to the radio's LIVE state and saves nothing on it.
        if (Rig != null && Rig.IsConnected)
        {
            var profilesSub = AddSubmenu(radio, "Profiles on This Radio");

            // The four answers, mutually exclusive. Checkmark only; the row
            // text is never rewritten with a state suffix. AddRadioChecked is
            // what makes that true (#680): AddChecked appended ": On" and
            // ": Off", so the reader called these three toggles, and a
            // toggle that will not toggle off.
            //
            // "Use My Transmit Audio Here" needs a transmit-audio profile
            // chosen, so it is greyed until one is, with the reason in its
            // label, the treatment the empty "Which Transmit Audio" list
            // below already gets (#680, defect 3). It could be armed with
            // nothing chosen, and then said "you have not chosen a profile"
            // after the fact. Choosing one under Which Transmit Audio arms it.
            // DRAFT labels.
            var presetNames = Rig.LocalTransmitAudioProfileNames();
            string? useMineNotYet = UseMyTransmitAudioNotYet(Rig.LocalTransmitAudioProfileChoice, presetNames);
            AddRadioChecked(profilesSub, "Use My Transmit Audio Here" + (useMineNotYet ?? ""),
                () => SetGuestProfileIntent(Radios.ProfileGuestIntent.UseMyTransmitAudio),
                () => Rig?.ProfileIntent == Radios.ProfileGuestIntent.UseMyTransmitAudio,
                enabled: useMineNotYet == null);
            AddRadioChecked(profilesSub, "Load All My Profiles Here",
                () => SetGuestProfileIntent(Radios.ProfileGuestIntent.LoadMineAndPutBack),
                () => Rig?.ProfileIntent == Radios.ProfileGuestIntent.LoadMineAndPutBack);
            AddRadioChecked(profilesSub, "Leave This Radio's Profiles Alone",
                () => SetGuestProfileIntent(Radios.ProfileGuestIntent.LeaveAlone),
                () => Rig?.ProfileIntent == Radios.ProfileGuestIntent.LeaveAlone);
            // The fourth answer, back to unanswered (#680, defect 2, ruled
            // 2026-11-08): an accidental answer can be undone, and the next
            // connect asks whoever owns the radio. Checked only while that
            // choice stands, not for every radio never answered: a radio of
            // the operator's with a connection history is pre-answered at
            // its next connect unless this row was chosen. DRAFT label.
            AddRadioChecked(profilesSub, "Ask Me at the Next Connect",
                () => SetGuestProfileIntent(Radios.ProfileGuestIntent.NotAnswered),
                () => Rig?.ProfileQuestionWaitsForNextConnect == true);

            // Which of the operator's transmit-audio profiles to use: one
            // answer out of the list, so a radio group, checkmark only, the
            // same as the three answers above (#680). Through AddChecked each
            // name was spoken with ": On" or ": Off", a toggle in words.
            var whichSub = AddSubmenu(profilesSub, "Which Transmit Audio");
            if (presetNames.Count == 0)
            {
                AddWired(whichSub, "No transmit audio profiles saved yet", () =>
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.no_presets")),
                    enabled: false);
            }
            else
            {
                foreach (var name in presetNames)
                {
                    var n = name; // capture per iteration
                    AddRadioChecked(whichSub, n, () => SetGuestTransmitAudioProfile(n),
                        () => string.Equals(Rig?.LocalTransmitAudioProfileChoice, n,
                                            System.StringComparison.OrdinalIgnoreCase));
                }
            }

            // ── Making the change stick (#117, #59) ──
            //
            // New Slice and Release Active Slice work and neither survives a
            // disconnect, because the radio restores its slice layout from its
            // own global profile on the next connect. This is what to DO about
            // that. It sat beside those two under Slice, Selection, on the
            // reasoning that the answer should sit at the question, until Noel
            // went looking for it after an evening at the radio and looked
            // here: "slice, selection, on radio profiles is a crappy place to
            // put it" (#760). It writes a profile, so it lives with the
            // profiles.
            //
            // The label says STATION and not SLICE deliberately. This writes a
            // global profile, which is the whole station — every slice, and
            // everything else the radio keeps in there. An operator who came
            // here thinking about one slice has to learn that in the label, not
            // afterwards from the consequences.
            AddWired(radio, "Save Station Setup to Radio", SaveStationSetupFromMenu);

            // The one-press restore of an autosave a prior session left off
            // (#499). Present ONLY when actually owed, so it is never a verb
            // that announces its own absence (#121).
            if (Rig.RadioProfileAutosaveOwedBackOn)
            {
                AddWired(radio, "Turn Profile Autosave Back On", () =>
                {
                    switch (Rig.TurnRadioProfileAutosaveBackOn())
                    {
                        case Radios.GuardedOutcome.Done:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.autosave_restored"));
                            break;
                        case Radios.GuardedOutcome.Skipped:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.autosave_already_on"));
                            break;
                        case Radios.GuardedOutcome.Refused:
                            break; // the guard already spoke
                        default:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile_guest.autosave_restore_failed"));
                            break;
                    }
                    RebuildCurrentMenu();
                });
            }

            // Offered put-back of a live transmit-audio snapshot a prior
            // session left (#499). Present only when there is one.
            if (Rig.HasStrandedLiveTransmitAudioSnapshot)
            {
                AddWired(radio, "Put This Radio's Own Transmit Audio Back", () =>
                {
                    SpeakAfterMenuClose(Rig.RestoreStrandedLiveTransmitAudio());
                    RebuildCurrentMenu();
                });
            }

            // Offered put-back of an EARLIER BUILD's restore point (the marker
            // design, superseded but still recognised). Present only when one
            // is on the radio.
            if (Rig.HasStrandedProfileRestorePoint)
            {
                AddWired(radio, "Put This Radio's Own Profiles Back", () =>
                {
                    var types = Rig.StrandedProfileRestorePoints.ToList();
                    SpeakAfterMenuClose(Rig.RestoreStrandedProfiles(types));
                    RebuildCurrentMenu();
                });
            }
        }
        AddWired(radio, "Connected Stations", () => ShowConnectedStations());
        // LocalPTT is a one-way claim: FlexLib only supports granting local
        // PTT to this client, never releasing it from here — hence "On".
        AddChecked(radio, "Local PTT On", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            if (Rig.LocalPTT)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.ptt.local_already_on"));
                return;
            }
            Rig.LocalPTT = true;
            // #128: a boolean that just became true answers back. Only the
            // success path tones — the already-on path above changed nothing,
            // and the rule is tied to the transition, not to the click.
            EarconPlayer.ToggleTone(true);
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.ptt.local_on"));
        }, () => Rig?.LocalPTT == true);

        // #686 follow-up (Noel, 2026-10-20 07:55, 08:09 and 09:41): "I'd let
        // the user know and offer to change it back ... I'd put it in the radio
        // menu, it'd be a helpful shortcut." On a radio not declared yours, JJ
        // Flexible never puts the mic input back to PC behind its owner's back;
        // the healer's sentence names this item instead, and pressing it is the
        // operator's own explicit choice. ALWAYS present, so it is where that
        // sentence says it is, and every press is answered. It queues the
        // write and waits for nothing, so it runs right here on the UI thread;
        // the radio's answer comes back a moment later and only a refusal is
        // spoken (12:28, the full duplex pattern). The PC-audio session is read
        // HERE, at the press, so the queued write can refuse if computer audio
        // stopped before it ran.
        AddWired(radio, "Switch Mic Input Back to PC", () =>
        {
            var rig = Rig;
            if (rig == null) { SpeakNoRadio(); return; }
            long session = rig.PcMicSessionToken;
            var result = rig.SwitchMicInputBackToPc(session);
            if (result.Sentence != null)   // null: the hold already spoke
                SpeakAfterMenuClose(result.Sentence, Radios.VerbosityLevel.Critical);
        });

        // QB Track I — the addressable transmit path Noel asked for:
        // Alt+R → T → P walks to the Power dialog with accelerators the whole
        // way. Same builder as Slice → Transmission (one room, two doors).
        var radioTxSub = AddSubmenu(radio, "&Transmit");
        BuildTransmitItems(radioTxSub);

        var loggingSub = AddSubmenu(radio, "Logging");
        // Stub audit (2026-08-21): Log Characteristics opens the real dialog
        // through the LogFileName command — it works outside Logging mode,
        // which is exactly where you set a log up. The Logging menu bar
        // builder explains why the other three stay honest stubs.
        AddCommand(loggingSub, "Log Characteristics", Radios.CommandValues.LogFileName);
        AddNotImplemented(loggingSub, "Import Log");
        AddNotImplemented(loggingSub, "Export Log");
        AddNotImplemented(loggingSub, "LOTW Merge");

        // ── Maintenance ── (QB Track A, 2026-08-07, Noel's call)
        // Second home for the radio-maintenance actions that otherwise live
        // only inside Settings → Radio Setup. Reboot goes through the SAME
        // shared flow as the hotkey and the Radio Setup step-7 button
        // (RadioMaintenance owns the no-radio announcement, the confirmation
        // that names other connected stations, and the deliberately absent
        // presence gate); firmware update opens the existing Radio Setup
        // surface whose step 3 is the firmware updater — no new firmware UI.
        AddSep(radio);
        AddWired(radio, "Reboot Radio", () =>
            RadioMaintenance.RebootWithConfirmation(Rig, _window.powerNowOff));
        AddWired(radio, "Update Radio Firmware", () => ShowSettingsDialog("Radio Setup"));

        AddSep(radio);
        AddWired(radio, "Exit", () => _window.CloseShellCallback?.Invoke());

        // === Slice ===
        // #584: the count is live and the ceiling is the model's, and an
        // impossible or unknown pair degrades to plain "Slice". The bar is
        // already rebuilt on every slice add and release (OnSliceCountChanged).
        string? sliceOccupancy = Rig?.SliceOccupancy;
        string sliceLabel = sliceOccupancy != null
            ? $"&Slice ({sliceOccupancy})"
            : "&Slice";
        var slice = AddPopup(bar, sliceLabel);

        if (Rig != null)
        {
            // Selection with active slice checkmark.
            // QB Track I fix (Track J audit): iterate OUR slices only —
            // mySlices holds just this client's slices, so positions beyond
            // MyNumSlices rendered as numeric labels that silently no-opped
            // on click under MultiFlex. Other stations' slices get one
            // honest, speaking summary entry instead of dead rows.
            var selSub = AddSubmenu(slice, "Selection");
            for (int i = 0; i < Math.Min(Rig.MyNumSlices, 8); i++)
            {
                int sliceNum = i;
                AddChecked(selSub, $"Slice {Rig.VFOToLetter(i)}",
                    () =>
                    {
                        if (Rig is not { } rig || !rig.ValidVFO(sliceNum)) { SpeakNoRadio(); return; }
                        // #1123 (Sprint 49 Track H2 bench round, item 8): a slice in
                        // another mode group changes the computer noise reduction, and
                        // the main window's poll said that BEFORE this row's "Slice A
                        // active", which then cut it and had it said again. The noise
                        // answer is held from the click and joined to the slice
                        // sentence once the menu has closed, as the mode rows do (#1117).
                        var noiseAnswer = _window.Noise.HoldModeAnswer();
                        rig.RXVFO = sliceNum;
                        string sentence = SliceSentence.Active(rig);
                        _window.Dispatcher.BeginInvoke(() => MenuModeSentence.SayWhenTheMenuHasClosed(
                            sentence,
                            stillCurrent: () => ReferenceEquals(Rig, rig) && rig.RXVFO == sliceNum,
                            noiseAnswer,
                            delay: ms => System.Threading.Tasks.Task.Delay(ms),
                            sayNow: (text, level) => Radios.ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Interrupt, level,
                                subject: Radios.Speech.SpeechSubject.ModeChoice)));
                    },
                    () => Rig?.RXVFO == sliceNum);
            }
            int otherSlices = Rig.TotalNumSlices - Rig.MyNumSlices;
            if (otherSlices > 0)
            {
                AddWired(selSub, $"{otherSlices} in use by other stations", () =>
                    SpeakAfterMenuClose(otherSlices == 1
                        ? Radios.Lexicon.Get("settings.slice.in_use_by_others_one",
                            ("otherSlices", otherSlices))
                        : Radios.Lexicon.Get("settings.slice.in_use_by_others_many",
                            ("otherSlices", otherSlices))));
            }

            AddSep(selSub);

            // New Slice
            AddWired(selSub, "New Slice", () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                int countBefore = Rig.MyNumSlices;
                if (Rig.NewSlice())
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.created",
                        ("count", countBefore + 1)));
                else
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.cannot_create_maximum"));
            });

            // Release Slice (only when WE have more than one slice — another
            // station's slices are not ours to release).
            // QB Track I fix (Track J audit): the old label baked the slice
            // letter in at menu-BUILD time while the handler acted on the
            // click-time RXVFO — label/action drift whenever the active slice
            // changed in between. The label no longer names a letter; the
            // click-time announcement speaks the letter actually released.
            if (Rig.MyNumSlices > 1)
            {
                AddWired(selSub, "Release Active Slice", () =>
                {
                    if (Rig == null) { SpeakNoRadio(); return; }
                    int toRemove = Rig.RXVFO;
                    if (Rig.MyNumSlices <= 1)
                    {
                        SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.cannot_release_last"));
                        return;
                    }
                    if (SliceReleasePlan.MoveTo(toRemove, Rig.MyNumSlices) is int)
                    {
                        var rig = Rig;
                        string removedLetter = rig.VFOToLetter(toRemove);
                        int countBefore = rig.MyNumSlices;
                        // #1123 (Sprint 49 Track H2, slice-mode round): the active
                        // slice changes here, so the noise answer is held from the
                        // click and joined to "Slice B released", as the Selection
                        // rows do; it was said before that sentence and again after.
                        var noiseAnswer = _window.Noise.HoldModeAnswer();
                        bool wasSplit = rig.IsSplit;
                        MoveOffBeforeRelease(rig, toRemove);
                        SaySliceAfterMenuClose(rig.RemoveSlice(toRemove)
                            ? SliceSentence.Released(rig, Radios.Lexicon.Get("settings.slice.released",
                                ("letter", removedLetter), ("count", countBefore - 1)), wasSplit)
                            : Radios.Lexicon.Get("settings.slice.cannot_release_this"), rig, noiseAnswer);
                    }
                });
            }

            // QB Track I — Transmit Slice submenu, mirroring Selection: one
            // entry per slice with the checkmark on the current TX slice,
            // plus an explicit clear. This is the discoverable door for what
            // was previously only the hidden T keypress on the Slice field.
            // Letters come from Slice.Letter via VFOToLetter (the radio's
            // truth — Track J's identity rule), never positional arithmetic.
            if (Rig.CanTransmit)
            {
                // MyNumSlices, not TotalNumSlices — TX can only move between
                // OUR slices (same J-audit dead-entry class as Selection).
                var txSliceSub = AddSubmenu(slice, "Transmit S&lice");
                for (int i = 0; i < Math.Min(Rig.MyNumSlices, 8); i++)
                {
                    int sliceNum = i;
                    AddChecked(txSliceSub, $"Slice {Rig.VFOToLetter(i)}",
                        () =>
                        {
                            if (Rig == null || !Rig.ValidVFO(sliceNum)) { SpeakNoRadio(); return; }
                            bool wasSplit = Rig.IsSplit;
                            if (Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = sliceNum))
                            {
                                // #1444 repair round eight: refused while an Audio Check holds the transmitter; the refusal, not a confirmation, is said after the menu closes.
                                SpeakAfterMenuClose(Radios.Lexicon.Get("audio.tune.not_during_check"));
                                return;
                            }
                            SpeakAfterMenuClose(SliceSentence.Transmit(Rig, wasSplit), subject: Radios.Speech.SpeechSubject.Split);
                        },
                        () => Rig?.TXVFO == sliceNum);
                }
                AddSep(txSliceSub);
                AddChecked(txSliceSub, "No Transmit Slice",
                    () =>
                    {
                        if (Rig == null) { SpeakNoRadio(); return; }
                        if (!Rig.HasTransmitSlice)
                        {
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.no_transmit_slice"));
                            return;
                        }
                        if (Rig.OperatorWriteRefusedByCheck(Rig.ClearTransmitSlice))
                        {
                            // #1444 repair round eight: refused while an Audio Check holds the transmitter; the refusal, not a confirmation, is said after the menu closes.
                            SpeakAfterMenuClose(Radios.Lexicon.Get("audio.tune.not_during_check"));
                            return;
                        }
                        SpeakAfterMenuClose(Radios.Lexicon.Get("settings.slice.transmit_cleared"));
                    },
                    () => Rig?.HasTransmitSlice == false);
            }

            BuildModeItems(slice);

            // Audio
            var audioSub = AddSubmenu(slice, "Audio");
            // Every row, including Audio Workshop, comes from AudioMenuLayout.
            // This used to append the workshop itself, as did the Classic Audio
            // menu below — the same row wired in two places, which is a second
            // copy of the menu's order living outside the menu's order. The
            // DSP submenu is the layout's one top-level-only row, so it is not
            // built here (#836).
            BuildAudioItems(audioSub, Radios.AudioMenuHost.SliceAudioSubmenu);

            // The radio's per-slice recorder (#787). Slice record and play
            // live under Slice (Noel, 2026-10-21 11:01); record to file and
            // play from computer are on the Audio menu.
            var recorderSub = AddSubmenu(slice, "Recorder");
            BuildSliceRecorderItems(recorderSub);

            // Slice management
            BuildSliceItems(slice);

            // Tuning — Sprint 26 Phase 8 expansion per Don's 2026-04-20 request.
            // "JJ Flexible in threes" pattern: every action on this submenu is
            // also reachable as a field keypress (on the FreqOut) or a global
            // hotkey. The menu is the third, discovery-friendly surface.
            var tuningSub = AddSubmenu(slice, "Tuning");

            // The Classic Tuning Mode item (Ctrl+Shift+M) stood here and on the
            // Tools menu. It went with the tuning modes (#1430, 2026-12-16).
            //
            // The "what are my steps right now?" announcement, for everyone.
            // Sprint 29 Track F (tuning unity) dropped the coarse/fine toggle
            // and the step-cycling pair; the step values themselves live in
            // Settings → Tuning.
            AddWired(tuningSub, "Speak Current Step\tShift+S", () => _window.TuningMenuSpeakStep());

            AddSep(tuningSub);

            AddWired(tuningSub, "RIT On/Off", () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                var rit = new FlexBase.RITData(Rig.RIT);
                rit.Active = !rit.Active;
                Rig.RIT = rit;
                EarconPlayer.ToggleTone(rit.Active);
                SpeakAfterMenuClose(rit.Active
                    ? Radios.Lexicon.Get("settings.rit.on")
                    : Radios.Lexicon.Get("settings.rit.off"));
            });
            AddWired(tuningSub, "XIT On/Off", () =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                var xit = new FlexBase.RITData(Rig.XIT);
                xit.Active = !xit.Active;
                Rig.XIT = xit;
                EarconPlayer.ToggleTone(xit.Active);
                SpeakAfterMenuClose(xit.Active
                    ? Radios.Lexicon.Get("settings.xit.on")
                    : Radios.Lexicon.Get("settings.xit.off"));
            });

            // Receiver
            var rxSub = AddSubmenu(slice, "Receiver");
            BuildReceiverItems(rxSub);

            // DSP is NOT here any more (#836). It moved to the top-level Audio
            // menu, acting on the active slice; Noel, 2026-10-27: "This should
            // not be in slice." Per-slice DSP inside each slice's submenu
            // comes with #586. DspOnAudioMenuTests refuses it coming back.

            // Antenna — RX/TX select, ATU (always), Diversity (always).
            // QB Track I: mnemonic N ("Audio" owns first-letter A), so
            // exploration by accelerator reaches it directly.
            var antSub = AddSubmenu(slice, "A&ntenna");
            BuildAntennaSelectItems(antSub);
            AddSep(antSub);
            // Sprint 31 Track R — the last silent absence in this submenu. The
            // four ATU items used to vanish whole on a radio without a tuner,
            // and from the keyboard "missing" and "not for this radio" feel
            // identical while only one of them is true. Same treatment Track A
            // gave Diversity directly below.
            string? atuGate = AtuGateMessage();
            if (atuGate != null)
            {
                AddWired(antSub, "Antenna tuner unavailable", () =>
                    SpeakAfterMenuClose(AtuGateMessage()
                        ?? Radios.Lexicon.Get("settings.atu.available_reopen")));
            }
            else
            {
                BuildATUItems(antSub);
                AddSep(antSub);
                AddWired(antSub, "Start tune\tCtrl+T", () =>
                {
                    // Repair round 2 of junk box batch 31: on the outcome where the
                    // press starts the ATU, the tuner's whole door is asked here,
                    // after the menu closes, so its lockout and teardown refusals
                    // are not cut by the menu closing; the tune carrier and "no
                    // tuner" keep RefuseTunePress, never the transmit rules.
                    if (Rig?.FlexTunerOn == false && Rig?.TuneAskedOrUp == false
                        && (Radios.TunePress.For(Rig.HasATU, Rig.FlexTunerType) == Radios.TunePressOutcome.AtuTune
                            ? ZeroPowerDoors.RefuseTunerStart(Rig, "the ATU menu", afterMenu: true)
                            : ZeroPowerDoors.RefuseTunePress(Rig, "the ATU menu", afterMenu: true))) return;
                    _window.StartATUTuneCycle();
                });
            }
            // Unconditional as of Sprint 30 Track A. The old
            // DiversityHardwareSupported guard meant a 1-SCU radio got no
            // diversity entry at all; BuildDiversityItems now explains itself
            // instead, which is the difference between "not for this radio"
            // and "this app forgot".
            {
                AddSep(antSub);
                BuildDiversityItems(antSub);
                BuildEscItems(antSub);
            }

            // Transmission (was "FM" — renamed for consistency with Classic
            // menu). QB Track I: contents now come from the shared
            // BuildTransmitItems builder — identical to Radio → Transmit, so
            // the two doors can never drift apart.
            var txSub = AddSubmenu(slice, "Transmission");
            BuildTransmitItems(txSub);
        }
        else
        {
            AddWired(slice, "Connect a radio first", SpeakNoRadio);
        }

        // === Band ===
        var band = AddPopup(bar, "&Band");
        if (Rig != null)
        {
            BuildBandItems(band);
        }
        else
        {
            AddWired(band, "Connect a radio first", SpeakNoRadio);
        }

        // === Filter ===
        var filter = AddPopup(bar, "Filt&er");
        if (Rig != null)
        {
            BuildFilterItems(filter);
        }
        else
        {
            AddWired(filter, "Connect a radio first", SpeakNoRadio);
        }

        // === ScreenFields (Panel Navigation) ===
        var screenFields = AddPopup(bar, "Scree&nFields");
        AddChecked(screenFields, "Show Field Panel", () =>
        {
            var panel = _window.FieldsPanel;
            bool newVisible = panel.Visibility != Visibility.Visible;
            panel.Visibility = newVisible ? Visibility.Visible : Visibility.Collapsed;
            _window.FieldsPanelUserVisible = newVisible;
            // Traced because this menu item is the ONLY operator-facing control
            // for the panel, so it is the first thing a "where did my fields go"
            // investigation must be able to rule in or out. On 2026-09-01 it was
            // suspected, wrongly, and the capture could not say (#500).
            // The SaveFieldsPanelVisibleCallback?.Invoke that stood here was a
            // no-op: the callback was never assigned anywhere. Deleted with it.
            Tracing.TraceLine($"ScreenFields: Show Field Panel toggled to {newVisible}",
                TraceLevel.Info);
            EarconPlayer.ToggleTone(newVisible);
            SpeakAfterMenuClose(newVisible
                ? Radios.Lexicon.Get("settings.field_panel.shown")
                : Radios.Lexicon.Get("settings.field_panel.hidden"));
        }, () => _window.FieldsPanel.Visibility == Visibility.Visible);
        AddSep(screenFields);
        AddWired(screenFields, "Noise Reduction and DSP\tCtrl+Shift+N",
            () => _window.FieldsPanel.ToggleCategory(0));
        AddWired(screenFields, "Audio\tCtrl+Shift+U",
            () => _window.FieldsPanel.ToggleCategory(1));
        AddWired(screenFields, "Receiver\tCtrl+Shift+R",
            () => _window.FieldsPanel.ToggleCategory(2));
        AddWired(screenFields, "Transmission\tCtrl+Shift+X",
            () => _window.FieldsPanel.ToggleCategory(3));
        AddWired(screenFields, "Antenna\tCtrl+Shift+A",
            () => _window.FieldsPanel.ToggleCategory(4));

        // === Audio ===
        var audio = AddPopup(bar, "Audi&o");
        // Same rows, same order, same shape whether a radio is connected or
        // not — see AudioMenuLayout. Parity with the Slice, Audio submenu is
        // now structural rather than something each caller has to remember;
        // the one deliberate difference is the DSP submenu, which only this
        // menu carries (#836).
        BuildAudioItems(audio, Radios.AudioMenuHost.AudioMenu);

        // === Tools ===
        var tools = AddPopup(bar, "&Tools");
        AddWired(tools, "Command Finder", () => ShowCommandFinderDialog());
        AddWired(tools, "Settings", () => ShowSettingsDialog());
        // Second door to the Settings Radios tab — per-radio configuration is
        // a destination of its own (rename a radio, pin its connection mode),
        // so it gets a direct entry rather than making users know which tab
        // holds it. Same one-concept-two-doors pattern as Radio Setup.
        AddWired(tools, "Configure Radio", () => ShowSettingsDialog("Per-radio settings"));
        // Sprint 30 Track D — the front door of the reporting pipeline, and the
        // replacement for the retired Help > Tracing. Tools is the operations
        // menu; there is no Operations menu in the native menu bar, which is
        // why CLAUDE.md's long-standing "Operations > Tracing" pointer was
        // wrong. Same deep-link pattern as Configure Radio.
        // Sprint 34 — the Fixer Tool's door. A submenu from the start rather
        // than a single item, ruled by Noel 2026-08-25: the tool is a stage
        // runner over a stage SET, and connection problems are the next set.
        // A submenu that grows costs nobody a relearn; an item that becomes a
        // submenu later costs everybody one.
        var fixSub = AddSubmenu(tools, "Fix");
        AddWired(fixSub, "Transmission problems...", () =>
            // MainWindow is a UserControl hosted in WinForms, not a Window, so
            // the owner is resolved the same way every other dialog here does
            // it. It can legitimately come back null; JJFlexDialog owns itself
            // to the main window in that case.
            Dialogs.FixerDialog.Show(() => Rig, System.Windows.Window.GetWindow(_window)));
        // Sprint 35 Track B — test runs persist as they happen (#251), so the
        // Test ID on a report is quotable against a saved copy. This is the
        // door to those copies: view, export, delete. It sits inside Fix
        // because a saved run is a Fix artifact, and the submenu is already
        // ruled to grow.
        //
        // NAMED FOR WHAT YOU CAN DO, not for what is behind it (#381). Noel:
        // "You have a menu that is called 'saved check runs' I'd might say view
        // or resume saved test runs." The old name told an operator what was in
        // there and not why they would open it — and the reason is the one
        // thing they cannot guess, that a stopped run can be picked up. The
        // exit prompt has offered exactly that since Sprint 40; this is the
        // other door to it and it advertised nothing.
        AddWired(fixSub, "View or resume saved test runs...", () =>
            Dialogs.FixerPastRunsDialog.Show(() => Rig,
                System.Windows.Window.GetWindow(_window)));

        // Sprint 36 Track C (#271) — the QSO signal analyzer's saved captures:
        // view, rename, export, delete. Top level of Tools, not inside Fix — a
        // capture is a measurement of a contact, not a repair artifact, and
        // the stop announcement names this exact route ("under Tools, Signal
        // captures"), so the words and the menu must agree.
        AddWired(tools, "Signal captures...", () =>
            Dialogs.SignalCapturesDialog.Show(System.Windows.Window.GetWindow(_window)));

        // RENAMED from "Diagnostics" 2026-08-25, and the rename is the point.
        // This item does not diagnose anything — it deep-links to the settings
        // tab that turns the diagnostic LOG on and saves a capture. Sitting a
        // thing called "Diagnostics" next to a thing called "Fix" invited
        // exactly the wrong guess about which one finds your problem. The name
        // now says what it is; "Diagnostic Log" is also what the design doc and
        // the help context already call it, so this narrows the vocabulary
        // rather than widening it.
        AddWired(tools, "Diagnostic Log", () => ShowSettingsDialog("Diagnostics"));
        // Sprint 45 Track I (#566): the operator alarms dialog. Found through
        // Command Finder by alarm, temperature, PA, voltage, threshold or
        // warning; no key of its own until #518 allocates the layer letter.
        AddWired(tools, "Operator alarms", () =>
            Dialogs.OperatorAlarmsDialog.Show(System.Windows.Window.GetWindow(_window)));
        // Sprint 29 Track D — manual update check. Lives next to Settings
        // since the Updates settings tab is its preference home; this entry
        // is the single-action trigger for the same flow.
        AddWired(tools, "Check for Updates", () => ShowCheckForUpdates());
        AddWired(tools, "Speak Status\tCtrl+Shift+S", () =>
        {
            // Delay speech so it fires after menu close + focus return,
            // otherwise NVDA's focus announcement stomps on the status.
            _window.Dispatcher.BeginInvoke(async () =>
            {
                await System.Threading.Tasks.Task.Delay(250);
                _window.SpeakStatusCallback?.Invoke();
            });
        });
        AddWired(tools, "Status Dialog\tCtrl+Alt+S", () =>
            _window.ShowStatusDialogCallback?.Invoke());
        // QB Track A stub audit: the registered StationLookup command was
        // already working (Ctrl+L, Command Finder) — the menu item was the
        // only dead door. Route through ExecuteCommandCallback so the menu,
        // the hotkey, and the Command Finder share one dispatch path.
        AddCommand(tools, "Station Lookup\tCtrl+L", CommandValues.StationLookup);
        AddSep(tools);
        AddWired(tools, "Enter Logging Mode", () => _window.EnterLoggingMode());
        AddSep(tools);
        // QB Track H (2026-08-07): the Hotkey Editor is the editable door into
        // the one Keys surface; Help → Key Assignments is the viewing door.
        AddWired(tools, "Hotkey Editor", () => ShowKeysSurface(editable: true));
        // Sprint 48 Track B (#307): the three chords that work while another
        // program has the keyboard, and the four-layer conflict report that
        // goes with choosing one. Beside the Hotkey Editor because it is the
        // other place an operator changes a key, and deliberately not inside
        // it: those are in-window bindings in five in-window scopes, and
        // these are taken from every program on the machine.
        //
        // Sprint 48 Track E: a DEEP LINK into Settings, as "Diagnostic Log"
        // is, not a dialog of its own. Noel, 2026-10-05: "no need for two
        // nested dialogs". The label stays "System-wide keys" on purpose —
        // the Keys dialog's rows and the Finder door say "Tools, System-wide
        // keys", and this item keeps that route true.
        AddWired(tools, "System-wide keys", () => ShowSettingsDialog(SystemWideKeysSettingsTab));
        // QB Track A stub audit: band-plan data (HamBands.Bands) and the WPF
        // ShowBandsDialog both existed, unconnected. Works without a radio —
        // the band table is static data.
        AddWired(tools, "Band Plans", () => ShowBandPlansDialog());
        AddWired(tools, "Feature Availability", () => ShowFeatureAvailability());
        // GPS / GNSS status and reference-oscillator selection. Lives next to
        // Feature Availability because it answers the same shape of question:
        // what hardware does this radio actually have, and is it working.
        AddWired(tools, "GPS and Reference", () =>
        {
            // 2026-08-06: reported "No radio connected" from this item while
            // connected, which the connected-state trace contradicts. Three
            // paths speak near-identical words, so each one traces and speaks
            // distinctly until the repro names the guilty path.
            var gpsRig = Rig;
            Tracing.TraceLine($"Menu: GPS and Reference (rig={(gpsRig == null ? "null" : "present")})", TraceLevel.Info);
            if (gpsRig == null) { SpeakAfterMenuClose(Radios.Lexicon.Get("settings.gps.no_radio")); return; }
            try
            {
                new Dialogs.GpsStatusDialog(gpsRig).ShowDialog();
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"Menu: GPS and Reference dialog failed: {ex}", TraceLevel.Error);
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.gps.window_failed"));
            }
        });
        // #420, DRAFT WORDING — the three items below all write text, so "as
        // Text" named nothing, and both exports prepare for a restore, so "for
        // Restore" named nothing either. Both were the wrong axis.
        //
        // The one thing that genuinely separates them is whether the item OPENS
        // THE STORED PROFILES, and everything else follows from it: opening a
        // profile means loading it on the radio, which moves the station,
        // shows up on every connected client, takes a minute or two, and is
        // best-effort to put back. Not opening them means an instant read that
        // touches nothing.
        //
        // So each label now ends with what it does to the radio, in the same
        // words, and all three diverge on the FIRST word — a menu is arrowed
        // through and heard, not scanned.
        //
        // #469: the comparison report walks profiles exactly as the restore
        // capture below does, so it carries the same guards. Repair round one
        // put them in the order that keeps every sentence true:
        //
        //   1. The walk is RESERVED at the press. A second press, of either
        //      report item, hears busy and never a start sentence.
        //   2. In the background, the plan is read — the radio's lists and the
        //      profile-loading permission — so what is said next names what
        //      will actually be loaded.
        //   3. Keyed transmit refuses only when the plan loads something, with
        //      a reason naming what. A report that loads nothing is read-only
        //      and runs keyed.
        //   4. The start sentence, true to the plan; the restore capture's
        //      four-second settle; then the walk, which asks transmit again
        //      before EVERY profile it loads (ProfileReporter.RunWalk).
        //
        // The walk runs in the BACKGROUND with spoken progress, because a
        // frozen window for a minute or two is, to a screen reader, a hang.
        // The path is still SPOKEN and the file still OPENS: that is how the
        // report is read. The reservation is released on every path.
        AddWired(tools, "Profile comparison report, loads each one", () =>
        {
            var reportRig = Rig;
            if (reportRig == null) { SpeakNoRadio(); return; }
            var reservation = ProfileReporter.TryReserveWalk();
            if (reservation == null)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.restore_export.busy"));
                return;
            }
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    using (reservation)
                    {
                        try
                        {
                            var plan = ProfileReporter.PlanComparison(reportRig);
                            string keyedRefusal = ProfileReporter.ComparisonTransmitRefusal(
                                plan, reportRig.Transmit);
                            if (keyedRefusal != null)
                            {
                                SpeakAfterMenuClose(keyedRefusal);
                                return;
                            }
                            SpeakAfterMenuClose(ProfileReporter.ComparisonStartSentence(plan));
                            // The restore capture's settle: give the start
                            // sentence room to finish, because the first
                            // progress line interrupts and the sentence that
                            // sets expectations must not lose the race to it.
                            System.Threading.Thread.Sleep(4000);
                            var report = ProfileReporter.GenerateReport(reservation, plan, reportRig,
                                progress => Radios.ScreenReaderOutput.Speak(
                                    progress,
                                    Radios.Speech.SpeechIntent.Latest,
                                    Radios.VerbosityLevel.Terse,
                                    coalesceKey: "profile-report-progress",
                                    subject: Radios.Speech.SpeechSubject.Progress));
                            // The last progress line is about a walk that has
                            // ended; whatever is said next must not have it
                            // rescued behind it.
                            Radios.ScreenReaderOutput.Supersede(
                                Radios.Speech.SpeechSubject.Progress, "the profile report finishing");
                            if (report.Refused != ProfileReporter.WalkRefusal.None)
                            {
                                Radios.ScreenReaderOutput.Speak(
                                    ProfileReporter.ComparisonRefusedSentence(report, plan),
                                    Radios.VerbosityLevel.Terse, interrupt: true);
                                return;
                            }
                            var path = ProfileReporter.SaveReport(report.Text);
                            // OPEN FIRST, THEN SPEAK — the order this item has
                            // always had, kept on purpose. A screen reader
                            // flushes its queue when the focused window changes,
                            // so a path spoken just before the file's window
                            // arrives is destroyed by it. Until #469 the file was
                            // opened synchronously and the path spoken 500 ms
                            // later (SpeakAfterMenuClose's delay), after the
                            // window change; the same order and delay are kept.
                            // The file is written by now, so a failure to OPEN
                            // it is not a failed report: trace it and still say
                            // the path.
                            try
                            {
                                ProfileReporter.OpenExport(path);   // not opened on an isolated run (#1255)
                            }
                            catch (Exception openEx)
                            {
                                Tracing.TraceLine($"Profile comparison report: saved, but opening {path} failed: {openEx}", TraceLevel.Warning);
                            }
                            System.Threading.Thread.Sleep(500);
                            // Critical, as the restore capture's: the delayed
                            // answer to a press made a minute ago, the only way
                            // back to the file, and — when any profile load was
                            // requested — the pointer to reload your own
                            // profile. When a profile was not put back it names
                            // the kind, the profile to select and what JJ
                            // Flexible last loaded (#1292), never where the
                            // radio IS: a load read back from FlexLib is not
                            // the radio's own report.
                            Radios.ScreenReaderOutput.Speak(
                                ProfileReporter.ComparisonFinishedSentence(report, path),
                                Radios.VerbosityLevel.Critical, interrupt: true);
                        }
                        catch (Exception ex)
                        {
                            // On a pool thread an escaped exception ends the
                            // process, so every failure is caught, traced and said.
                            Tracing.TraceLine($"Profile comparison report: {ex}", TraceLevel.Error);
                            Radios.ScreenReaderOutput.Speak(
                                Radios.Lexicon.Get("settings.profile.report_failed", ("error", ex.Message)),
                                Radios.VerbosityLevel.Critical, interrupt: true);
                        }
                    }
                });
            }
            catch
            {
                // The task never started, so nothing else will release it.
                reservation.Dispose();
                throw;
            }
        });
        // #227: everything the radio holds, as plain text, BEFORE a factory
        // reset takes it all. Read-only and safe any time — unlike Profile
        // Report above, which loads each profile to compare them. The path is
        // SPOKEN, not just shown: an export the operator cannot find is not
        // an export.
        AddWired(tools, "Quick settings export, read only", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            try
            {
                var export = ProfileReporter.GenerateStationSettingsExport(Rig);
                var path = ProfileReporter.SaveStationSettingsExport(
                    export, Rig.ConnectedSerial);
                SpeakAfterMenuClose(Radios.Lexicon.Get(
                    "settings.station_export.saved", ("path", path)));
                ProfileReporter.OpenExport(path);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"Quick settings export: {ex}", TraceLevel.Error);
                SpeakAfterMenuClose(Radios.Lexicon.Get(
                    "settings.station_export.failed", ("error", ex.Message)));
            }
        });
        // The RESTORE-GRADE export — the capture half of #414. A radio's
        // settings largely live INSIDE its profiles, and the text export
        // above cannot see into a profile it has not loaded. This one walks
        // every stored profile — global, TX, mic — and writes what each holds
        // as key = value lines, then puts the original profiles back and
        // checks. Background, because the walk loads each profile on the
        // radio in turn and takes a minute or two: frozen UI for that long
        // reads as a hang. Progress and the saved path are SPOKEN.
        //
        // #469 repair round one: the walk is RESERVED at the press. It used to
        // be taken only when the reporter ran, after the four-second settle,
        // so two presses inside that window both spoke the start sentence and
        // one then said busy. Now the second press hears busy and nothing
        // else, and the reservation is released on every path inside the
        // task. Then, as the comparison report does, the PLAN is read before
        // anything is said: keyed transmit refuses only when the plan loads
        // something, and the start sentence names what will load, or makes no
        // loading promise when nothing will. Transmit is asked again after the
        // settle, and before every profile the walk loads.
        AddWired(tools, "Full restore capture, loads every profile", () =>
        {
            var restoreRig = Rig;
            if (restoreRig == null) { SpeakNoRadio(); return; }
            var reservation = ProfileReporter.TryReserveWalk();
            if (reservation == null)
            {
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.restore_export.busy"));
                return;
            }
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    using (reservation)
                    {
                        try
                        {
                            var plan = ProfileReporter.PlanRestoreCapture(restoreRig);
                            // The walk rewrites power, filters and antennas mid-load.
                            string keyedRefusal = ProfileReporter.RestoreTransmitRefusal(
                                plan, restoreRig.Transmit);
                            if (keyedRefusal != null)
                            {
                                SpeakAfterMenuClose(keyedRefusal);
                                return;
                            }
                            SpeakAfterMenuClose(ProfileReporter.RestoreStartSentence(plan));
                            // Give the start announcement room to finish: the first
                            // progress line interrupts, and the one sentence that
                            // sets expectations must not lose the race to it.
                            System.Threading.Thread.Sleep(4000);
                            var export = ProfileReporter.GenerateRestoreGradeExport(reservation, plan, restoreRig,
                                progress => Radios.ScreenReaderOutput.Speak(
                                    progress,
                                    Radios.Speech.SpeechIntent.Latest,
                                    Radios.VerbosityLevel.Terse,
                                    coalesceKey: "restore-export-progress"));
                            if (export.Refused == ProfileReporter.WalkRefusal.Transmitting)
                            {
                                // The plan's own refusal, naming only what would
                                // load — the same sentence the first check uses.
                                Radios.ScreenReaderOutput.Speak(
                                    ProfileReporter.RestoreRefusedSentence(export, plan),
                                    Radios.VerbosityLevel.Terse, interrupt: true);
                                return;
                            }
                            var savedPath = ProfileReporter.SaveRestoreGradeExport(
                                export.Text, restoreRig.ConnectedSerial);
                            // Critical on purpose: this is the delayed answer to a
                            // command the operator gave a minute ago, and the
                            // not-put-back variants are a safety fact — the radio
                            // may be sitting on the wrong profile.
                            Radios.ScreenReaderOutput.Speak(
                                ProfileReporter.RestoreFinishedSentence(export, savedPath),
                                Radios.VerbosityLevel.Critical, interrupt: true);
                            ProfileReporter.OpenExport(savedPath);
                        }
                        catch (Exception ex)
                        {
                            Tracing.TraceLine($"Full restore capture: {ex}", TraceLevel.Error);
                            Radios.ScreenReaderOutput.Speak(
                                Radios.Lexicon.Get("settings.restore_export.failed", ("error", ex.Message)),
                                Radios.VerbosityLevel.Critical, interrupt: true);
                        }
                    }
                });
            }
            catch
            {
                // The task never started, so nothing else will release it.
                reservation.Dispose();
                throw;
            }
        });
        AddSep(tools);
        AddWired(tools, "Export Profiles", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            bool success = Rig.ExportProfileDatabase();
            if (!success)
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.export_failed"));
        });
        AddWired(tools, "Import Profiles", () =>
        {
            if (Rig == null) { SpeakNoRadio(); return; }
            // Refused by the change-nothing hold is already spoken (#477).
            if (Rig.ImportProfileDatabase() == Radios.GuardedOutcome.Failed)
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.import_failed"));
        });
        AddSep(tools);
        AddWired(tools, "View Test Results", () => _window.ShowTestResultsCallback?.Invoke());
        // #329: this was AddNotImplemented for as long as anyone can remember,
        // while both WPF dialogs for it sat finished in the tree since Sprint 9
        // and the Hotkey Editor was already telling operators that CW message
        // keys are "managed under CW Messages".
        // Sprint 48 Track A (#151): "Messages", not "CW Messages" — a slot
        // now carries a recording for voice modes as well as CW text.
        AddWired(tools, "Manage Messages", () => _window.ManageCWMessagesCallback?.Invoke());
        AddSep(tools);
        AddWired(tools, "Audio Workshop\tCtrl+Shift+W", () =>
            Dialogs.AudioWorkshopDialog.ShowOrFocus(Rig, 0));

        // === Help (shared) ===
        BuildHelpPopup(bar);

        return bar;
    }

    private void BuildBandItems(IntPtr parent)
    {
        // Helper: check if current RX frequency is in the given band
        Func<Bands.BandNames, bool> isOnBand = (band) =>
        {
            if (Rig == null) return false;
            var bi = Bands.Query(Rig.RXFrequency);
            return bi != null && bi.Band == band;
        };

        // Main bands (F3-F9)
        AddChecked(parent, "160m\tF3", () => _window.BandJump(Bands.BandNames.m160), () => isOnBand(Bands.BandNames.m160));
        AddChecked(parent, "80m\tF4", () => _window.BandJump(Bands.BandNames.m80), () => isOnBand(Bands.BandNames.m80));
        AddChecked(parent, "40m\tF5", () => _window.BandJump(Bands.BandNames.m40), () => isOnBand(Bands.BandNames.m40));
        AddChecked(parent, "20m\tF6", () => _window.BandJump(Bands.BandNames.m20), () => isOnBand(Bands.BandNames.m20));
        AddChecked(parent, "15m\tF7", () => _window.BandJump(Bands.BandNames.m15), () => isOnBand(Bands.BandNames.m15));
        AddChecked(parent, "10m\tF8", () => _window.BandJump(Bands.BandNames.m10), () => isOnBand(Bands.BandNames.m10));
        AddChecked(parent, "6m\tF9", () => _window.BandJump(Bands.BandNames.m6), () => isOnBand(Bands.BandNames.m6));
        AddSep(parent);

        // WARC bands (Shift+F3-F6)
        AddChecked(parent, "60m\tShift+F3", () => _window.BandJump(Bands.BandNames.m60), () => isOnBand(Bands.BandNames.m60));
        AddChecked(parent, "30m\tShift+F4", () => _window.BandJump(Bands.BandNames.m30), () => isOnBand(Bands.BandNames.m30));
        AddChecked(parent, "17m\tShift+F5", () => _window.BandJump(Bands.BandNames.m17), () => isOnBand(Bands.BandNames.m17));
        AddChecked(parent, "12m\tShift+F6", () => _window.BandJump(Bands.BandNames.m12), () => isOnBand(Bands.BandNames.m12));
        AddSep(parent);

        // Navigation
        AddWired(parent, "Band Up\tAlt+Up", () => _window.BandNavigate(1));
        AddWired(parent, "Band Down\tAlt+Down", () => _window.BandNavigate(-1));
        AddSep(parent);

        // 60m channel navigation
        AddWired(parent, "60m Channel Up\tAlt+Shift+Up", () => _window.SixtyMeterChannelNavigate(1));
        AddWired(parent, "60m Channel Down\tAlt+Shift+Down", () => _window.SixtyMeterChannelNavigate(-1));
    }

    #endregion

    #region Logging Menu Bar

    private IntPtr BuildLoggingMenuBar()
    {
        var bar = CreateMenu();

        // === Log ===
        // Stub audit (2026-08-21): five of these answered "not yet
        // implemented" for features that already work through the command
        // layer — most visibly Log Statistics, which Ctrl+J, L had been
        // speaking for sprints while the menu denied it existed. The stubs
        // that remain are honest: Import/Export/LOTW Merge have WPF dialogs
        // built (Sprint 9 Track B) but no glue to a log session yet, and
        // Reset Confirmations has no implementation anywhere.
        var log = AddPopup(bar, "&Log");
        AddCommand(log, "New Entry\tCtrl+N", Radios.CommandValues.NewLogEntry);
        AddCommand(log, "Write Entry\tCtrl+W", Radios.CommandValues.LogFinalize);
        AddCommand(log, "Search Log\tCtrl+Shift+F", Radios.CommandValues.SearchLog);
        // #310: this was AddNotImplemented because LogOpenFullForm dead-ended
        // in a MainWindow stub, and the comment here said so — an honest "not
        // yet" in preference to a silent no-op, which was the right call at the
        // time. The stub is gone and the command reaches the same full log form
        // Alt+C already opens, so the menu can have it.
        AddCommand(log, "Full Log Form\tCtrl+Alt+L", Radios.CommandValues.LogOpenFullForm);
        AddSep(log);
        // LogFileName is the working door to the characteristics dialog, and
        // Ctrl+Shift+N (CommandValues.LogCharacteristicsDialog) now arrives at
        // the same one — #310 pointed its callout at the shared route rather
        // than at the stub it used to dead-end in. Either would do here; this
        // one stays because it is the route the other two callers already use.
        AddCommand(log, "Log Characteristics", Radios.CommandValues.LogFileName);
        AddNotImplemented(log, "Import Log");
        AddNotImplemented(log, "Export Log");
        AddNotImplemented(log, "LOTW Merge");
        AddSep(log);
        AddCommand(log, "Log Statistics\tCtrl+J, Alt+L", Radios.CommandValues.LogStats);
        AddSep(log);
        AddNotImplemented(log, "Reset Confirmations");

        // === Navigate ===
        var navigate = AddPopup(bar, "&Navigate");
        AddStub(navigate, "First Entry");
        AddStub(navigate, "Previous Entry");
        AddStub(navigate, "Next Entry");
        AddStub(navigate, "Last Entry");

        // === Mode ===
        var mode = AddPopup(bar, "&Mode");
        // The two exits, one to each tuning mode, became one item when the
        // tuning modes went (#1430). DRAFT label, awaiting Codex.
        AddWired(mode, "Exit Logging Mode", () => _window.ExitLoggingMode());

        // === Help (shared) ===
        BuildHelpPopup(bar);

        return bar;
    }

    #endregion

    #region Help Menu (shared)

    private void BuildHelpPopup(IntPtr bar)
    {
        var help = AddPopup(bar, "&Help");
        // #40 residual: "What's New" was the only Help item WITH a mnemonic,
        // which made the menu's access-key story inconsistent. Every item
        // carries one now, unique within the menu (see the class doc's
        // ampersand carve-out — native menus render them cleanly).
        AddWired(help, "&Help Topics\tF1", () => HelpLauncher.ShowHelp());
        AddWired(help, "Keyboard &Reference", () => HelpLauncher.ShowHelp("KeyboardReference"));
        AddWired(help, "What's &New", () => HelpLauncher.ShowHelp("WhatsNew"));
        AddSep(help);
        // QB Track H (2026-08-07): ONE Key Assignments item (the old
        // Alphabetical / By Function duplicates opened the same dialog three
        // times over). Arrangement is a combo inside the surface now.
        AddWired(help, "&Key Assignments", () => ShowKeysSurface(editable: false));
        // Help > Tracing is GONE. It opened a dialog that could not tell you
        // whether tracing was on, started traces the archive could not see, and
        // wrote them to Documents where nothing rotates or bundles them. Its job
        // is now Tools > Diagnostics, which deep-links to Settings >
        // Diagnostics. See docs/planning/active/diagnostic-log-surface.md §2.
        AddSep(help);
        AddWired(help, "&Earcon Explorer", () =>
            Dialogs.AudioWorkshopDialog.ShowOrFocus(Rig, "Earcon Explorer"));
        AddSep(help);
        // Each item takes its own first letter (ruled by Noel 2026-12-16):
        // Key Assignments K, About A. About used to take "b" because Key
        // Assignments held A.
        AddWired(help, "&About", () =>
        {
            var dialog = new Dialogs.AboutDialog
            {
                Rig = Rig,
                SpeakCallback = (msg, interrupt) => Radios.ScreenReaderOutput.Speak(msg, interrupt)
            };
            dialog.ShowDialog();
            // Restore focus to the JJ Flexible Home after the dialog closes.
            // Without this, WPF returns focus to whatever unnamed parent
            // container was last focused, and screen readers announce
            // generic role text like "pane" — leaving the user unsure of
            // where they are. Re-focusing FreqOut triggers the standard
            // home-arrival announcement via DisplayBox_GotKeyboardFocus,
            // restoring orientation cleanly. 2026-04-24 fix flagged by Noel
            // after Phase 8c-ii About dialog rework.
            //
            // Through FocusHome (Sprint 30 Track A): with no radio the
            // frequency display is COLLAPSED behind the rescue page, and
            // Focus() on a collapsed element quietly fails — which is the exact
            // "focus lands nowhere" this comment was written to prevent.
            _window.FocusHome();
        });
    }

    #endregion

    #region Helpers

    /// <summary>
    /// BUG-023: If already connected, confirm before connecting to a different radio.
    /// </summary>
    private void ConnectWithConfirmation()
    {
        if (Rig != null && Rig.IsConnected)
        {
            var confirm = new Dialogs.ConfirmActionDialog(
                Radios.Lexicon.Get("connect.switch_radio.title"),
                Radios.Lexicon.Get("connect.switch_radio.body"),
                question: Radios.Lexicon.Get("connect.switch_radio.question"),
                yesLabel: Radios.Lexicon.Get("connect.switch_radio.yes_label"));
            if (confirm.ShowDialog() != true) return;
        }

        // Sprint 42 Track D (#395): the whole connect flow — picker,
        // Connecting window, Start — runs inside this call, and its window
        // churn must not narrate itself over the connect narration. The end
        // request sits in a finally so a cancelled picker or a thrown
        // connect can never leave the scope stuck; the finish decides
        // between "the narration owns the announcement" and "run the
        // return-to-app landing".
        _window.BeginConnectFlowQuiet("menu connect command", door: true);
        try
        {
            _window.SelectRadioCallback?.Invoke();
        }
        finally
        {
            _window.EndConnectFlowQuiet("menu connect flow returned", door: true);
        }
    }

    /// <summary>Add a popup (dropdown) menu to the menu bar.</summary>
    private IntPtr AddPopup(IntPtr menuBar, string text)
    {
        var popup = CreatePopupMenu();
        AppendMenuW(menuBar, MF_POPUP, (UIntPtr)popup, text);
        // Track name for screen reader announcement (strip & accelerator prefix)
        _popupNames[popup] = text.Replace("&", "");
        return popup;
    }

    /// <summary>Add a submenu to a parent popup menu.</summary>
    private IntPtr AddSubmenu(IntPtr parentPopup, string text)
    {
        var sub = CreatePopupMenu();
        AppendMenuW(parentPopup, MF_POPUP, (UIntPtr)sub, text);
        return sub;
    }

    /// <summary>
    /// Add a menu item with a specific handler. Pass <paramref name="enabled"/>
    /// false to grey it — the row stays present, stays arrow-reachable, and
    /// stays where it was, which is what keeps first-letter navigation stable
    /// (#214). A greyed item raises no WM_COMMAND, so its handler will not run.
    /// </summary>
    private void AddWired(IntPtr popup, string text, Action handler, bool enabled = true)
    {
        int id = _nextId++;
        AppendMenuW(popup, MF_STRING | (enabled ? 0 : MF_GRAYED), (UIntPtr)id, text);
        _handlers[id] = handler;
        _itemNames[id] = text;
    }

    internal static CommandValues? ModeCommand(string mode) => mode.ToUpperInvariant() switch
    {
        "USB" => CommandValues.ModeUSB,
        "LSB" => CommandValues.ModeLSB,
        "CW" => CommandValues.ModeCW,
        "AM" => CommandValues.ModeAM,
        "FM" => CommandValues.ModeFM,
        "DIGU" => CommandValues.ModeDIGU,
        "DIGL" => CommandValues.ModeDIGL,
        _ => null,
    };

    internal static string ModeShortcut(KeyCommands? commands, CommandValues command)
    {
        var key = commands?.Lookup(command)?.KeyDef.Key ?? System.Windows.Forms.Keys.None;
        return key != System.Windows.Forms.Keys.None && commands?.Lookup(key)?.KeyDef.Id == command
            ? "\t" + KeyManifest.FormatKey(key) : "";
    }

    /// <summary>Add a checkable menu item — checkmark updated dynamically via WM_INITMENUPOPUP.</summary>
    private void AddChecked(IntPtr popup, string text, Action handler, Func<bool> stateGetter,
                            bool enabled = true)
    {
        int id = _nextId++;
        AppendMenuW(popup, MF_STRING | (enabled ? 0 : MF_GRAYED), (UIntPtr)id, text);
        _handlers[id] = handler;
        _itemNames[id] = text;
        _checkItems.Add((popup, id, stateGetter, text, enabled));
    }

    /// <summary>
    /// Add one of the Audio menu's noise toggles: a check item whose state is
    /// written after its name and before its shortcut (S10, see
    /// <see cref="_noiseToggleItems"/>).
    /// </summary>
    private void AddNoiseToggle(IntPtr popup, string text, Action handler, Func<bool> stateGetter, bool enabled = true)
    {
        AddChecked(popup, text, handler, stateGetter, enabled);
        // The id AddChecked just registered, as AddRadioChecked takes it.
        _noiseToggleItems.Add(_checkItems[^1].id);
    }

    /// <summary>
    /// The one place a noise toggle's row is rewritten. ModifyMenuW REPLACES
    /// an item's flags along with its text, so a rewrite with MF_STRING alone
    /// clears the MF_CHECKED that CheckMenuItem set a line earlier, and a
    /// running engine's row stopped being natively checked (repair round 1,
    /// Codex's first finding). The check state goes in the same call, so text
    /// and mark always agree.
    /// </summary>
    private static void RewriteNoiseToggle(IntPtr popup, int id, string baseText, bool isOn) =>
        ModifyMenuW(popup, (uint)id, MF_BYCOMMAND | MF_STRING | (isOn ? MF_CHECKED : MF_UNCHECKED), (UIntPtr)id,
            NoiseToggleRowText(baseText, isOn));

    /// <summary>
    /// A noise toggle's row as the menu shows it: the name (with any marker
    /// it carries), then its state, then the shortcut after the tab, so a
    /// screen reader reads "Legacy NR, Off, Ctrl+J, N, N" (S10, ruled by Noel
    /// 2026-11-11 20:29). A row with no shortcut reads "Favourite, Off".
    /// </summary>
    internal static string NoiseToggleRowText(string text, bool isOn)
    {
        text ??= "";
        int tab = text.IndexOf('\t');
        string name = tab < 0 ? text : text.Substring(0, tab);
        string shortcut = tab < 0 ? "" : text.Substring(tab);
        string state = Radios.Lexicon.Get(isOn ? "audio.noise_menu.state_on" : "audio.noise_menu.state_off");
        return Radios.Lexicon.Get("audio.noise_menu.row_state", ("row", name), ("state", state)) + shortcut;
    }

    /// <summary>
    /// Add one member of a mutually exclusive group — a mode, a band, a
    /// selection. Checkmark only: the row's text is never rewritten with a
    /// state suffix.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this exists rather than an <see cref="AddChecked"/> call
    /// (#311).</b> The slice Mode submenu had no state at all — every entry
    /// went in through <c>AddWired</c>, which takes no state getter, so
    /// nothing could ever set MF_CHECKED and a screen reader had nothing to
    /// report. Arrowing the menu was a guess-and-exit loop: leave to hear what
    /// mode you are in, then go back in. Every neighbouring submenu — slice
    /// select, TX slice, Classic tuning, the band jumps — already marked its
    /// state, which is what made this one surprising.
    /// </para>
    /// <para>
    /// <b>But it is not the toggle case.</b> <c>AddChecked</c> also rewrites
    /// the row as "{text}: On" or "{text}: Off" so a toggle announces its
    /// state in words. Applied to ten modes that reads out nine "Off"s on the
    /// way to one "On", and on a row whose text is <c>"USB\tAlt+U"</c> the
    /// suffix lands inside the accelerator column. The checkmark alone is what
    /// a radio group needs, and it is what the reader already speaks.
    /// </para>
    /// </remarks>
    private void AddRadioChecked(IntPtr popup, string text, Action handler, Func<bool> stateGetter,
                                 bool enabled = true)
    {
        AddChecked(popup, text, handler, stateGetter, enabled);
        // The id AddChecked just allocated, taken from the row it just
        // registered rather than predicted from _nextId. Predicting it works
        // today and would silently mark the wrong row the day id allocation
        // changes — and a wrong row here is a mode that announces itself
        // "checked" when it is not.
        int id = _checkItems[^1].id;
        _radioGroupItems.Add(id);
        // A greyed member of a group still says whether it is the answer:
        // the popup refresh skips greyed rows (a greyed toggle has no state),
        // but one answer of three greyed and unmarked would leave the group
        // with no answer at all (#680, defect 3).
        if (!enabled)
        {
            try
            {
                if (stateGetter()) CheckMenuItem(popup, (uint)id, MF_BYCOMMAND | MF_CHECKED);
            }
            catch { /* a state read must not stop the menu being built */ }
        }
    }

    // ── Verbs that are not there yet, and how they should say so ──
    //
    // Sprint 32 Track H. Both helpers below used to add a NORMAL, enabled menu
    // item that announced its own absence only after the operator had arrowed
    // to it and pressed Enter. That asymmetry is the whole problem: a sighted
    // user sees a greyed item, reads "unavailable" from its appearance in
    // passing, and never tries it — while a keyboard and screen-reader operator
    // pays the full round trip first, every time, on every one of the nineteen
    // items that used these.
    //
    // Disable, hide, or label — any of the three beats it. These do two: the
    // item is greyed, so the screen reader says "unavailable" as the operator
    // arrives on it, and the state is in the LABEL too, so the announcement
    // carries the reason rather than only the fact. Greyed items are still
    // reachable by arrow key on Windows menus, so nothing becomes undiscoverable
    // — the operator learns the feature exists and that it is not ready, in one
    // pass, without pressing anything.
    //
    // The handlers stay wired. A disabled item raises no WM_COMMAND so they will
    // not run, but they cost nothing and they are the record of what the item is
    // meant to become.

    /// <summary>
/// Add a menu item that routes through the registered command layer —
    /// the same dispatch the hotkeys and the Command Finder use, so the menu
    /// can never grow its own diverging version of a feature. Exists because
    /// the Logging menu's Log Statistics item still answered "not yet
    /// implemented" for sprints after Ctrl+J, L started working: the same
    /// feature gave two different answers depending on which door you came
    /// through, and the menu — the door a new operator finds first — was the
    /// one that lied (stub audit, 2026-08-21).
    /// </summary>
    private void AddCommand(IntPtr popup, string text, Radios.CommandValues command)
    {
        // Strip the accelerator column and mnemonic marker for speech.
        string spokenName = text.Split('	')[0].Replace("&", "");
        AddWired(popup, text, () =>
        {
            if (_window.ExecuteCommandCallback != null)
                _window.ExecuteCommandCallback(command);
            else
                SpeakAfterMenuClose(Radios.Lexicon.Get("settings.menu.not_available",
                    ("spokenName", spokenName)));
        });
    }

    /// <summary>
    /// Add a menu item whose implementation is not wired yet. Greyed, and says
    /// so in its label. Speaks an honest "not yet implemented" — the old text
    /// claimed "not yet connected to radio", which was a lie for stubs and sent
    /// users hunting for a connection problem that didn't exist (QB Track A,
    /// 2026-08-07).
    /// </summary>
    private void AddNotImplemented(IntPtr popup, string text)
    {
        int id = _nextId++;
        AppendMenuW(popup, MF_STRING | MF_GRAYED, (UIntPtr)id,
            $"{text} - not yet implemented");
        _itemNames[id] = text + " (not implemented)";
        _handlers[id] = () =>
        {
            Tracing.TraceLine($"Menu: {text} (not yet wired)", TraceLevel.Info);
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.menu.not_implemented", ("text", text)));
        };
    }

    /// <summary>Add a stub menu item, greyed, labelled "coming soon".</summary>
    private void AddStub(IntPtr popup, string text)
    {
        int id = _nextId++;
        AppendMenuW(popup, MF_STRING | MF_GRAYED, (UIntPtr)id, $"{text} - coming soon");
        _itemNames[id] = text + " (coming soon)";
        _handlers[id] = () =>
        {
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.menu.coming_soon", ("text", text)));
        };
    }

    /// <summary>A Mode row: the same request as the mode keys, so a mode is said as selected only when the radio was asked for it.</summary>
    internal void ChooseModeFromMenu(string m)
    {
        if (Rig is not { } rig) { SpeakNoRadio(); return; }
        if (!Radios.ModeCycle.Contains(Radios.ModeCycle.KnownModes(rig.RadioModeList), m))
        {
            // The same sentence SetMode refuses with (DRAFT there).
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.mode.not_on_radio",
                ("mode", Radios.ModeWords.Spoken(m))));
            return;
        }
        // The radio is asked AT THE CLICK, so the request captures the
        // slice the operator is on now (#1117, repair round 1: asked
        // half a second later, a newer choice or another slice could
        // be overwritten). Only the sentence waits for the menu to
        // close, with the noise controller's answer held behind it.
        var noiseAnswer = _window.Noise.HoldModeAnswer();
        int slice = rig.RXVFO;
        if (_window.AskRadioForMode(rig, m) is { } refusal)
        {
            noiseAnswer.Dispose();
            SayModeRefusalAfterMenuClose(refusal);
            return;
        }
        int choice = _window.ModeChoices;
        SayModeAfterMenuClose(Radios.Lexicon.Get("settings.mode.selected", ("m", Radios.ModeWords.Spoken(m))), rig, slice, choice, noiseAnswer);
    }

    /// <summary>Next and Previous Mode.</summary>
    internal void CycleModeFromMenu(int direction) =>
        SayCycledModeAfterMenuClose(_window.CycleModeQuietly(direction, SayModeRefusalAfterMenuClose));

    /// <summary>Why no mode was asked for, once the menu has closed; dropped if a mode has been chosen since.</summary>
    private void SayModeRefusalAfterMenuClose(string refusal)
    {
        int choice = _window.ModeChoices;
        SpeakAfterMenuClose(refusal, stillTrue: () => _window.ModeChoices == choice);
    }

    /// <summary>
    /// Speak a message after the menu closes. Uses a 150ms delay so the screen reader
    /// picks up the speech after the menu closes and focus returns to the main window.
    /// </summary>
    /// <summary>
    /// Next and Previous Mode from the Slice menu: the row asks for the mode at
    /// the click, through the same write Alt+M uses (<c>CycleModeQuietly</c>),
    /// and its word is said here once the menu has closed. Said at the click it
    /// was cut by the menu's own close announcements, live on the 8600, and the
    /// noise sentence behind it was lost (#1117, repair round 1). The hold is
    /// taken after the write, in the same handler: the radio's confirmation
    /// reaches the noise controller through the dispatcher, so it cannot arrive
    /// before this returns. No radio: silent, as Alt+M has always been.
    /// </summary>
    private void SayCycledModeAfterMenuClose(string? mode)
    {
        if (mode == null || Rig is not { } rig) return;
        SayModeAfterMenuClose(Radios.ModeWords.Spoken(mode), rig, rig.RXVFO, _window.ModeChoices, _window.Noise.HoldModeAnswer());
    }

    /// <summary>
    /// A mode row's sentence, said once the menu has closed, with the noise
    /// controller's answer joined to it as one interrupting utterance under its
    /// own subject (see <see cref="MenuModeSentence"/> for why, from the 8600
    /// harness), and dropped if a newer mode choice, another radio or another
    /// slice came first.
    /// </summary>
    private void SayModeAfterMenuClose(string sentence, FlexBase rig, int slice, int choice, JJFlexWpf.IModeAnswerHold noiseAnswer)
    {
        _window.Dispatcher.BeginInvoke(() => MenuModeSentence.SayWhenTheMenuHasClosed(
            sentence,
            stillCurrent: () => _window.ModeChoices == choice && ReferenceEquals(Rig, rig) && rig.RXVFO == slice,
            noiseAnswer,
            delay: ms => System.Threading.Tasks.Task.Delay(ms),
            sayNow: (text, level) => Radios.ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Interrupt, level,
                subject: Radios.Speech.SpeechSubject.ModeChoice)));
    }

    /// <summary>
    /// A slice row's sentence once the menu has closed, with the noise
    /// controller's answer to a change of mode group held from the click and
    /// joined to it (#1123; Sprint 49 Track H2): the path the mode rows use, so
    /// the slice is said first and the noise sentence once.
    /// </summary>
    private void SaySliceAfterMenuClose(string sentence, FlexBase rig, JJFlexWpf.IModeAnswerHold noiseAnswer) =>
        _window.Dispatcher.BeginInvoke(() => MenuModeSentence.SayWhenTheMenuHasClosed(
            sentence,
            stillCurrent: () => ReferenceEquals(Rig, rig),
            noiseAnswer,
            delay: ms => System.Threading.Tasks.Task.Delay(ms),
            sayNow: (text, level) => Radios.ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Interrupt, level,
                subject: Radios.Speech.SpeechSubject.ModeChoice)));

    private void SpeakAfterMenuClose(string message,
        Radios.VerbosityLevel level = Radios.VerbosityLevel.Terse, Func<bool>? stillTrue = null, string? subject = null)
    {
        _window.Dispatcher.BeginInvoke(async () =>
        {
            // 500ms: NVDA needs time to process menu-close event internally.
            // Interrupt: cut off NVDA's window title re-announcement so user hears
            // the actual result (e.g., "Antenna 1") instead of the title first.
            await System.Threading.Tasks.Task.Delay(500);
            // A sentence about a value that has changed again in those 500 ms
            // is not said (round eight, Codex F3): the newer change has its
            // own readout, and this one would now be false.
            if (stillTrue != null && !stillTrue())
            {
                Tracing.TraceLine("SpeakAfterMenuClose: not said, no longer true: " + message, TraceLevel.Info);
                return;
            }
            Radios.ScreenReaderOutput.Speak(message, level, interrupt: true, subject: subject);
        });
    }

    /// <summary>
    /// For <see cref="SpeakAfterMenuClose"/>: whether a receive filter write's
    /// sentence is still true after the wait, checked against the rig and
    /// connection the write was made on, not whatever rig the window holds by
    /// then; a refusal is retired by a later write that ran (#747 round nine,
    /// <see cref="Radios.FilterWriteFreshness"/>).
    /// </summary>
    private Func<bool> FilterStillIs(FlexBase originatingRig, Radios.FilterApplied applied)
        => Radios.FilterWriteFreshness.StillTrue(originatingRig, applied, transmit: false, windowRig: () => Rig);

    /// <summary>As <see cref="FilterStillIs"/>, for the transmit filter.</summary>
    private Func<bool> TxFilterStillIs(FlexBase originatingRig, Radios.FilterApplied applied)
        => Radios.FilterWriteFreshness.StillTrue(originatingRig, applied, transmit: true, windowRig: () => Rig);

    /// <summary>
    /// Radio ▸ Radio Rescue — Noel's name, and his reason: the rescue page
    /// arrives on its own three minutes after the radio goes, and nobody should
    /// have to wait that out when they already know the session is over.
    ///
    /// <para>Present on EVERY radio in every state rather than appearing only
    /// while disconnected, which is the same rule as the gated items below: an
    /// item that comes and goes teaches the operator nothing, while one that is
    /// always there and explains itself teaches them what it is for. It also
    /// makes the item discoverable BEFORE the day they need it, which is the
    /// only day exploring a menu is expensive.</para>
    /// </summary>
    private void ShowRadioRescue()
    {
        if (Rig != null && Rig.IsConnected)
        {
            // Never tear down a working session from a menu item whose name
            // sounds helpful. Explain instead, and name the radio so the
            // operator can tell this is a real connection and not a stale claim.
            string name = NonEmpty(Rig.RadioNickname)
                ?? Radios.Lexicon.Get("connect.rescue.your_radio_fallback");
            SpeakAfterMenuClose(Radios.Lexicon.Get(
                "connect.rescue.already_connected", ("name", name)));
            return;
        }

        if (_window.InRescueMode)
        {
            _window.FocusHome();
            SpeakAfterMenuClose(Radios.Lexicon.Get("connect.rescue.already_showing"));
            return;
        }

        // The operator asked for it, so the lead is short — they do not need to
        // be told why they are here. Focus goes through FocusHome, the funnel
        // that is correct with no radio; the page's own name carries the rest.
        _window.EnterRescueMode(Radios.Lexicon.Get("connect.rescue.entering"));

        if (!_window.InRescueMode)
        {
            // EnterRescueMode declines while a rig object still exists, and one
            // survives a cancelled picker without ever having connected — the
            // exact state Track A documented in SelectRadio. Rather than let an
            // item the operator deliberately chose do nothing at all, say so.
            // Silence here would be the same defect this sprint is closing,
            // committed by the fix for it.
            SpeakAfterMenuClose(Radios.Lexicon.Get("connect.rescue.not_available_yet"));
            return;
        }

        _window.FocusHome();
    }

    /// <summary>
    /// Radio ▸ Disconnect — tear the radio down and SAY SO.
    ///
    /// <para>Sprint 31 Track R, from Noel on 2026-08-19: "disconnecting
    /// announces nothing." Established from the code rather than guessed at,
    /// and the cause is not the one it looked like. This item never used the
    /// PendingDisconnectLead mechanism at all — it called CloseRadioCallback
    /// (globals.CloseTheRadio) directly, a path that has never announced
    /// anything in any version. The lead belongs to SelectRadio, the SWITCH
    /// path, which hands its message to the radio picker that arrives a beat
    /// later. Disconnect opens no window, so it had nothing to hand a message
    /// to and simply said nothing.</para>
    ///
    /// <para>That also settles why speech is correct HERE when it is wrong
    /// there: the flush hazard is a window CHANGE. Disconnect produces none —
    /// the shell stays put and only Home's contents change — so an utterance
    /// timed after the menu closes survives to be heard. Same rule as always:
    /// information belongs to the surface that holds focus, and here that
    /// surface never moved.</para>
    ///
    /// <para>Critical rather than Terse: losing the radio is a state change the
    /// operator has to hear whatever their verbosity setting is.</para>
    ///
    /// <para>#360, 2026-08-28, measured from the operator's ears and a
    /// reader-side capture: pressing Disconnect produced 2.2 seconds of
    /// complete silence, then the Home landing announcement, then the news —
    /// "Disconnected" arriving 4.6 seconds after the keypress, BEHIND a
    /// sentence about where focus landed. The teardown runs synchronously on
    /// the UI thread for seconds, so the old shape — tear down, then
    /// SpeakAfterMenuClose — could not say anything until the work was done,
    /// and a keypress that produces nothing for two seconds reads as a dead
    /// key (#338's defect, recreated here). The shape now: acknowledge the
    /// press FIRST ("Disconnecting from X"), hand that to the reader, then run
    /// the teardown, then state the completed event — QUEUED, not
    /// interrupting, so it can never again cancel its own companions and
    /// arrives as the final word. The whole sequence is deferred past the
    /// menu-close beat because a native menu's dismissal makes the reader
    /// cancel and re-announce; anything spoken synchronously here dies in
    /// that cancel.</para>
    /// </summary>
    private void DisconnectAndSaySo()
    {
        // A second press inside the deferred half-second must not stack a
        // second teardown behind the first.
        if (_disconnectInFlight) return;

        var rig = Rig;
        string? radioName = null;

        // Sprint 33 Track K. The offer goes HERE and not inside
        // FlexBase.Disconnect, which is the obvious-looking place and is wrong:
        // Disconnect is also reached from Dispose and from application
        // shutdown, where putting up a modal means a dialog owned by a window
        // that is being torn down underneath it. This is the deliberate,
        // operator-initiated path, on the UI thread, with the application still
        // fully alive — the only place the question can be asked safely.
        //
        // Before SuppressSpeech is set, so the offer's own announcements are
        // heard, and before the teardown, which disposes the rig. When the
        // offer shows a dialog, the dialog itself acknowledges the keypress —
        // a window that arrives carries its own title.
        OfferStationSaveBeforeDisconnect(rig);

        if (rig != null)
        {
            radioName = NonEmpty(rig.RadioNickname);
            // Keep the radio layer quiet, exactly as SelectRadio does. FlexBase's
            // own message exists for UNEXPECTED drops, where nothing else is
            // explaining what happened; here we are the explanation, and two
            // voices racing is worse than either alone.
            try { rig.SuppressSpeech = true; } catch { /* never block the disconnect */ }
        }

        _disconnectInFlight = true;
        _window.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                // Same 500 ms SpeakAfterMenuClose waits: the reader needs the
                // menu-close event to finish before speech survives.
                await System.Threading.Tasks.Task.Delay(500);

                // The acknowledgment — the press has been heard, the work is
                // starting. Interrupting, to cut the reader's own window-title
                // re-announcement exactly as SpeakAfterMenuClose does.
                Radios.ScreenReaderOutput.Speak(
                    radioName == null
                        ? Radios.Lexicon.Get("connect.disconnecting_plain")
                        : Radios.Lexicon.Get("connect.disconnecting_from", ("radioName", radioName)),
                    Radios.VerbosityLevel.Critical, interrupt: true);

                // Read the name BEFORE this: the callback disposes the rig.
                // Blocks this thread for the duration of the teardown; the
                // acknowledgment is already the reader's to finish.
                _window.CloseRadioCallback?.Invoke();

                // The completed event, once it is true — queued, so it lands
                // behind the Home landing announcements instead of cancelling
                // them (the old interrupt=True here is what killed
                // "Disconnected" and "Session closed" mid-word in the #360
                // capture), and last, so the news is the final word.
                Radios.ScreenReaderOutput.Speak(
                    radioName == null
                        ? Radios.Lexicon.Get("connect.disconnected_plain")
                        : Radios.Lexicon.Get("connect.disconnected_from", ("radioName", radioName)),
                    Radios.Speech.SpeechIntent.Queue,
                    Radios.VerbosityLevel.Critical);
            }
            finally
            {
                _disconnectInFlight = false;
            }
        });
    }

    /// <summary>True from the moment Radio ▸ Disconnect is accepted until its
    /// deferred teardown-and-announce sequence finishes (#360).</summary>
    private bool _disconnectInFlight;

    /// <summary>Add a separator line.</summary>
    private void AddSep(IntPtr popup)
    {
        AppendMenuW(popup, MF_SEPARATOR, UIntPtr.Zero, null);
    }

    #endregion

    #region Dialog Launchers — Sprint 16 Track C

    /// <summary>
    /// Open the one Keys surface (QB Track H). Editable from Tools →
    /// Hotkey Editor; viewing from Help → Key Assignments. Works with or
    /// without a radio — key bindings are app state, not radio state.
    /// </summary>
    /// <summary>
    /// The Settings tab header the system-wide keys live under (#307, Sprint
    /// 48 Track E). One name, used by the Tools deep link and by the Keys
    /// dialog's route, so the two cannot drift apart.
    /// </summary>
    internal const string SystemWideKeysSettingsTab = "System-wide keys";

    private void ShowKeysSurface(bool editable)
    {
        var commands = _window.KeyCommandsRef;
        if (commands == null)
        {
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.keys.data_unavailable"));
            return;
        }
        var dialog = new Dialogs.KeysDialog(commands, editable);
        dialog.ShowDialog();

        // Sprint 48 Track E: a system-wide row is listed here and configured
        // in Settings. The dialog cannot open Settings over itself without
        // the modal-inside-a-modal Noel ruled out, so it closes and asks us
        // to; one door closes, the next opens, no nesting.
        if (dialog.OpenSettingsAtTab != null)
            ShowSettingsDialog(dialog.OpenSettingsAtTab);
    }

    /// <summary>
    /// Show the Command Finder dialog with all available commands.
    /// </summary>
    private void ShowCommandFinderDialog()
    {
        var dialog = new Dialogs.CommandFinderDialog
        {
            GetCommands = () => _window.GetCommandFinderItemsCallback?.Invoke()
                ?? new List<Dialogs.CommandFinderItem>(),
            ExecuteCommand = (tag) => _window.ExecuteCommandCallback?.Invoke(tag),
            SpeakText = (msg) => Radios.ScreenReaderOutput.Speak(msg),
            CurrentMode = _window.ActiveUIMode.ToString()
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// Public deep-link entry: open Settings, optionally already sitting on a
    /// named tab ("Radio Setup", "Network", ...). Used by advisory dialogs so
    /// "Open Radio Setup" is a button, not directions.
    /// </summary>
    public void OpenSettings(string? tab = null) => ShowSettingsDialog(tab);

    /// <summary>
    /// Show the Settings dialog (PTT, Tuning, License, Audio tabs).
    /// </summary>
    private void ShowSettingsDialog(string? openAtTab = null)
    {
        var pttConfig = _window.CurrentPttConfig ?? new PttConfig();
        var handlers = _window.FreqHandlers;
        // The handlers' steps with a radio, the operator's saved steps without
        // (#346 repair one): what the next connect will use.
        var (coarseStep, fineStep) = _window.StepSizesForSettings();
        var licenseConfig = handlers?.License;
        // With no radio since launch Home holds no license: Settings edits the
        // operator's own, read as startup reads it, and saves it if changed.
        var noRadioLicense = licenseConfig == null ? LicenseWithoutRadio.ForCurrentOperator() : null;
        licenseConfig ??= noRadioLicense?.License;

        // User-scope config lives at BaseConfigDir (root). The FreqHandlers
        // GetConfigDirectory delegate returns BaseConfigDir regardless of
        // connection state -- this is how user-global preferences (calibration
        // unlocks, typing sound) stay visible in Settings even when no radio
        // is connected.
        //
        // #856, 2026-10-30: it does NOT, on a launch with no radio. FreqHandlers
        // is built only at power-on (MainWindow.EnsureFreqOutHandlers), so the
        // delegate was null, the dialog opened on DEFAULTS, OK pushed those
        // defaults live (verbosity back to Chatty, volumes, devices), and the
        // root save below never ran. Broken since 82fe262b (2026-04-17). The
        // settings root itself is known from startup, and honours
        // JJFLEX_CONFIG_DIR, so it is the fallback.
        string? rootConfigDir = handlers?.GetConfigDirectory?.Invoke() ?? Radios.RadioConfig.AppDataRoot;

        AudioOutputConfig audioConfig;
        if (_window.OpenParms != null)
        {
            // Connected: load the per-radio config (radio-specific fields) and
            // merge user-global fields from root. Root is authoritative for
            // TuningHash and TypingSound -- the unlock handler always writes
            // them there, and changes made in Settings OK also persist there.
            audioConfig = AudioOutputConfig.Load(_window.OpenParms.ConfigDirectory);
            if (!string.IsNullOrEmpty(rootConfigDir))
            {
                var rootConfig = AudioOutputConfig.Load(rootConfigDir);
                if (!string.IsNullOrEmpty(rootConfig.TuningHash))
                    audioConfig.TuningHash = rootConfig.TuningHash;
                if (rootConfig.TypingSound != TypingSoundMode.Beep)
                    audioConfig.TypingSound = rootConfig.TypingSound;
                // #642, #863: root decides these, with a radio or without.
                audioConfig.TakeOperatorChoicesFrom(rootConfig);
            }
            _window.CurrentAudioConfig = audioConfig;
        }
        else if (!string.IsNullOrEmpty(rootConfigDir))
        {
            // Disconnected: load directly from root. TuningHash (unlock state)
            // and TypingSound preference are visible; radio-specific fields
            // show whatever was last saved there. Changes persist back to
            // root on Settings OK.
            audioConfig = AudioOutputConfig.Load(rootConfigDir);
        }
        else
        {
            audioConfig = new AudioOutputConfig();
        }

        // The shared noise favourites as Settings opens with them: its Apply writes the list only when Settings
        // itself changed it since, and then only that change (the words repair, Codex's blocker 1).
        var favouritesAtOpen = AudioOutputConfig.CopyNoiseFavourites(audioConfig.NoiseFavourites);
        var dialog = new Dialogs.SettingsDialog(pttConfig, coarseStep, fineStep, licenseConfig, audioConfig);
        // With no radio the PTT tab edits a throwaway (its settings are saved
        // per operator beside a radio's configuration); the commit says so
        // rather than "Settings saved." (the 8600 bench's Fail 3, #496).
        dialog.PttSettingsHaveAHome = _window.CurrentPttConfig != null;
        dialog.FreqHandlers = _window.FreqHandlers;
        dialog.Noise = _window.Noise;
        // The Audio tab's device picker needs audioDevices.xml. Prefer the path
        // the connect handed us; fall back to the one globals publishes at
        // startup, so the picker still works with no radio connected.
        dialog.AudioDevicesFile =
            _window.OpenParms?.AudioDevicesFile ?? _window.AudioDevicesFilePath;
        dialog.Rig = _window.RigControl;
        // Settings → Radio Setup → Restart shares the hotkey binding's reboot flow;
        // this is the one piece it cannot reach on its own, since the display state
        // reset lives on MainWindow.
        dialog.OnRebootInitiated = _window.powerNowOff;
        if (_window.OpenParms != null)
        {
            dialog.ConfigDirectory = _window.OpenParms.ConfigDirectory;
            dialog.OperatorName = _window.OpenParms.GetOperatorName?.Invoke();
        }
        else if (Radios.OperatorChange.Current is { HasOperator: true, ConfigDirectory: { } root } op)
        {
            // #1341: settings are intents, so the operator's filter presets are
            // edited with no radio too, from the file Home loads them from: the
            // settings root's Radios folder, under the operator's unique name
            // (LicenseWithoutRadio.ForCurrentOperator resolves the licence the
            // same way). With no operator at all the editor still refuses, and
            // says it needs one.
            dialog.ConfigDirectory = System.IO.Path.Combine(root, "Radios");
            dialog.OperatorName = op.OperatorName;
        }
        dialog.NoRadioLicense = noRadioLicense;
        if (openAtTab != null && dialog.SelectTabByHeader(openAtTab))
        {
            // Sprint 31 Track R: selecting the tab is not the same as LANDING on
            // it. Selection is a visual fact; without focus the dialog opens and
            // the screen reader announces the title plus whatever WPF happened to
            // focus first, so a deep link taken from the rescue page could leave
            // an operator who cannot see the tab strip with no evidence they
            // arrived anywhere other than plain Settings.
            //
            // Focusing the selected category folds the arrival into the dialog's
            // own opening announcement — the same principle as
            // PendingDisconnectLead, applied to a category instead of a window
            // title. Deferred to Loaded because focus set before the window
            // exists is discarded; this is the sibling of the papercut already
            // commented in SettingsDialog ("focusing a field on an unselected
            // tab fails silently"), pointing the other way.
            //
            // Sprint 32 Track G (task #134): this was `landed.Focus()` on the
            // selected TabItem, which worked only while the tab strip was a
            // real focusable visual. Settings now navigates by a category list
            // and the strip is templated away, so focusing the TabItem would
            // silently do nothing — turning a deep link into exactly the
            // no-evidence arrival the comment above exists to prevent.
            dialog.Loaded += (_, _) => dialog.FocusCategory();
        }

        // Track C (OK/Apply convention): the app-side application + persistence
        // runs after EVERY successful commit — Apply-and-stay included — not
        // only after the dialog closes. This used to live in an
        // if-result-was-true block below, which would have made Apply a
        // dialog-local illusion that evaporated on Cancel-after-Apply.
        dialog.SettingsApplied = () =>
        {
            _window.ApplySettingsChanges(dialog.CoarseTuneStep, dialog.FineTuneStep, audioConfig);

            // Persist user-scope fields to root so they're available in any
            // subsequent session regardless of which radio is connected. When
            // connected, ApplySettingsChanges above has already captured and
            // saved the whole config (there is no save at power-off, #1339).
            // When disconnected, this is the only persist path for user
            // changes made in Settings.
            //
            // CW fields matter at app startup BEFORE any connect -- the
            // MainWindow constructor loads these from root so CW delegates are
            // live + CwNotificationsEnabled is set in time for AS to fire at
            // connect-start. Without these being in root, AS was silently
            // skipping because the flag was false until per-radio PowerOn.
            // The list of what is carried lives with the config now (#855),
            // so a test can run the same path: AudioOutputConfig.PersistUserScope.
            if (!string.IsNullOrEmpty(rootConfigDir))
                AudioOutputConfig.PersistUserScope(audioConfig, rootConfigDir);
            // The noise favourites are shared (Sprint 49 words, S2), and written only
            // when Settings changed them, as that change alone, onto the list on disk
            // (the words repair: an Apply that changed a volume put the list Settings
            // opened with back over another instance's newer one). With no radio,
            // Settings edited a copy loaded from the root, while the noise controller
            // and its bracket keys read the window's config, which a disconnect leaves
            // in place: that one takes the list now on disk. Repair round two: so does
            // Settings' own config, which with a radio IS the window's, and the window
            // shows it again when it changed (another instance's change, merged in).
            var shownBefore = AudioOutputConfig.CopyNoiseFavourites(audioConfig.NoiseFavourites);
            var liveBefore = _window.CurrentAudioConfig is { } liveNow ? AudioOutputConfig.CopyNoiseFavourites(liveNow.NoiseFavourites) : null;
            var written = AudioOutputConfig.ApplySettingsFavourites(audioConfig, ref favouritesAtOpen, _window.CurrentAudioConfig, rootConfigDir);
            // A favourite Settings changed is no longer an open noise layer's to take back (repair round two).
            if (written != null) _window.Noise?.NoteFavouritesWrittenElsewhere(written);
            if (!NoiseFavouritesMerge.Same(shownBefore, audioConfig.NoiseFavourites))
                dialog.ShowNoiseFavouritesAgain();   // refills the list, and hands the slots the shared delay's set (#873)
            else if (liveBefore != null && _window.CurrentAudioConfig is { } liveAfter && !NoiseFavouritesMerge.Same(liveBefore, liveAfter.NoiseFavourites))
                _window.Noise?.PublishSharedDelays();
        };

        dialog.ShowDialog();

        // Always apply typing sound after Settings (config may have been saved even on Cancel)
        if (_window.FreqHandlers != null)
            _window.FreqHandlers.TypingSound = audioConfig.TypingSound;

        // An update downloaded from Settings' Check now: Settings applied its
        // edits and closed itself, and the app now asks the exit questions,
        // launches the update on go, and closes so it can install.
        if (dialog.DownloadedUpdate != null)
            _window.InstallDownloadedUpdate(dialog.DownloadedUpdate);
    }

    /// <summary>
    /// Sprint 29 Track D — Tools → Check for Updates command. Manual
    /// trigger for the same flow Settings → Updates → Check now runs:
    /// fetch the manifest for the user's selected channel, compare
    /// against the running version, surface either an "up to date"
    /// confirmation or the Update available dialog.
    ///
    /// Defers when the user has an active radio session so we don't
    /// pull the rug out mid-QSO per the "no update prompts during
    /// active radio sessions" rule. They can still get the dialog
    /// from Settings → Updates if they want to force it.
    /// </summary>
    private void ShowCheckForUpdates()
    {
        if (Rig != null && Rig.IsConnected)
        {
            var confirm = new Dialogs.ConfirmActionDialog(
                Radios.Lexicon.Get("connect.update.advisory_title"),
                Radios.Lexicon.Get("connect.update.while_connected_body"),
                question: Radios.Lexicon.Get("connect.update.while_connected_question"),
                yesLabel: Radios.Lexicon.Get("connect.update.while_connected_yes_label"));
            if (confirm.ShowDialog() != true) return;
        }

        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("connect.update.checking"),
            Radios.VerbosityLevel.Terse, true);

        _ = RunUpdateCheckAsync();
    }

    private async System.Threading.Tasks.Task RunUpdateCheckAsync()
    {
        try
        {
            var settings = JJFlexUpdater.UpdaterSettings.Load();
            var service = new JJFlexUpdater.UpdaterService();
            var available = await service.CheckForUpdateAsync(settings.Channel)
                                         .ConfigureAwait(true);

            settings.LastCheckUtc = DateTimeOffset.UtcNow;
            settings.Save();

            if (available is null)
            {
                string upToDate = Radios.Lexicon.Get("connect.update.up_to_date",
                    ("channel", settings.Channel.ToDisplayString()));
                Radios.ScreenReaderOutput.Speak(
                    upToDate,
                    Radios.VerbosityLevel.Critical, true);
                MessageBox.Show(
                    upToDate,
                    Radios.Lexicon.Get("connect.update.check_title"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // SkippedVersion: the user has already said "skip this one."
            // Honor that — they can still see it via Settings → Updates if
            // they want to reverse course.
            if (string.Equals(settings.SkippedVersion, available.AvailableVersion,
                              StringComparison.OrdinalIgnoreCase))
            {
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("connect.update.skipped_version",
                        ("version", available.AvailableVersion)),
                    Radios.VerbosityLevel.Critical, true);
                return;
            }

            var dialog = new Dialogs.UpdateAvailableDialog(available);
            if (dialog.ShowDialog() == true && dialog.Prepared != null)
                _window.InstallDownloadedUpdate(dialog.Prepared);
        }
        catch (Exception ex)
        {
            string unreachable = Radios.Lexicon.Get("connect.update.unreachable");
            Radios.ScreenReaderOutput.Speak(
                unreachable,
                Radios.VerbosityLevel.Critical, true);
            Dialogs.AdvisoryDialog.Show(Radios.Lexicon.Get("connect.update.advisory_title"),
                unreachable + "\n\n" + ex.Message);
        }
    }

    /// <summary>
    /// Show the connected-stations list (QB Track A stub audit). The WPF
    /// ShowStationNamesDialog existed unused since the migration; FlexBase
    /// exposes the station list directly.
    /// </summary>
    private void ShowConnectedStations()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        List<string> stations;
        try
        {
            stations = Rig.Stations
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"ShowConnectedStations: {ex.Message}", TraceLevel.Error);
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.stations.list_unreadable"));
            return;
        }
        if (stations.Count == 0)
        {
            // The dialog silently self-closes on an empty list — say why
            // nothing appeared instead of letting the click go silent.
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.stations.none_connected"));
            return;
        }
        var dialog = new Dialogs.ShowStationNamesDialog { StationNames = stations };
        dialog.ShowDialog();
    }

    /// <summary>
    /// Show the band-plans browser (QB Track A stub audit). Mirrors the old
    /// WinForms ShowBands form: pick a band (optionally license class and
    /// mode), get the band edges and division breakdown. Static data — works
    /// with no radio connected; when a radio is present the current band and
    /// a mode guess are preselected.
    /// </summary>
    private void ShowBandPlansDialog()
    {
        // Index 0 of the license/mode lists means "All" (no filter), matching
        // the enums' "none" member — the dialog treats index 0 the same way.
        // License choices stay in enum order. Mode choices omit duplicate
        // filters, so map their list positions through listedModes (#1393:
        // Phone and CW, USB and SSB were three choices returning the same
        // divisions; one choice, "Phone, including SSB", stands for all three).
        // The words are the app's own (#1312): the class names Settings shows
        // (never "technition"), and the mode names the notices say.
        var licenseNames = Enum.GetValues(typeof(Bands.Licenses)).Cast<Bands.Licenses>()
            .Select(l => l == Bands.Licenses.none ? Lexicon.Get("settings.band.license_all") : LicenseConfig.ClassLabel(l))
            .ToArray();
        var listedModes = BandPlanModeChoices;
        var modeNames = listedModes.Select(BandPlanModeWord).ToArray();
        // The band list maps a position to a band through this array rather
        // than casting the position (#1282): a retired band (9 cm) keeps its
        // enum slot for band memory but is not listed.
        var listedBands = Bands.TheBands.Where(b => !b.Retired).Select(b => b.Band).ToArray();
        var bandNames = Bands.TheBands.Where(b => !b.Retired).Select(b => b.Name).ToArray();

        int initialBand = -1;
        int initialMode = -1;
        var rig = Rig;
        if (rig != null)
        {
            var current = Bands.Query(rig.RXFrequency);
            if (current != null) initialBand = Array.IndexOf(listedBands, current.Band);
            string mode = rig.Mode ?? "";
            initialMode = BandPlanInitialModeIndex(mode);
        }

        var dialog = new Dialogs.ShowBandsDialog
        {
            BandNames = bandNames,
            LicenseNames = licenseNames,
            ModeNames = modeNames,
            InitialBandIndex = initialBand,
            InitialLicenseIndex = 0,
            InitialModeIndex = initialMode,
            QueryBands = (bandIdx, licenseIdx, modeIdx) =>
            {
                if (bandIdx < 0 || bandIdx >= listedBands.Length) return null;
                var band = listedBands[bandIdx];
                return BandPlanResult(band, licenseIdx, modeIdx);
            }
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// The Band Plans picker's mode choices, in list order (#1393): every
    /// filter once. USB and SSB are left out because the browser's filter
    /// treats them exactly as Phone and CW (<see cref="Bands.Allows"/>), which
    /// is listed as "Phone, including SSB". Position 0 is "All".
    /// </summary>
    internal static readonly Bands.Modes[] BandPlanModeChoices = Enum.GetValues<Bands.Modes>()
        .Where(m => m is not (Bands.Modes.USB or Bands.Modes.SSB)).ToArray();

    /// <summary>
    /// The Band Plans result for <paramref name="band"/>, with the licence and
    /// mode pickers at the given positions (0 is "All"). The mode position is
    /// mapped through <see cref="BandPlanModeChoices"/> (#1393), never cast.
    /// </summary>
    internal static string BandPlanResult(Bands.BandNames band, int licenseIdx, int modeIdx)
    {
        var listedModes = BandPlanModeChoices;
        bool haveLicense = licenseIdx > 0;
        bool haveMode = modeIdx > 0 && modeIdx < listedModes.Length;
        Bands.BandItem result;
        if (haveLicense && haveMode)
            result = Bands.Query(band, (Bands.Licenses)licenseIdx, listedModes[modeIdx]);
        else if (haveLicense)
            result = Bands.Query(band, (Bands.Licenses)licenseIdx);
        else if (haveMode)
            result = Bands.Query(band, listedModes[modeIdx]);
        else
            result = Bands.Query(band);
        return result == null ? "No band plan entry found." : FormatBandPlan(result);
    }

    /// <summary>A Band Plans mode choice in words: the phone choice is its
    /// own name (#1393), because the result and the boundary notice still
    /// name each division's actual mark ("Phone and CW", "USB").</summary>
    internal static string BandPlanModeWord(Bands.Modes m) => m switch
    {
        Bands.Modes.none => Lexicon.Get("settings.band.license_all"),
        Bands.Modes.PhoneCW => Lexicon.Get("settings.band.filter_phone"),
        Bands.Modes.MCW => Lexicon.Get("settings.band.mode_mcw"),
        Bands.Modes.M60Data => Lexicon.Get("settings.band.mode_60m_data"),
        _ => FreqOutHandlers.FormatMode(m),
    };

    /// <summary>The picker position Band Plans preselects for a slice in
    /// <paramref name="sliceMode"/>: CW for a CW slice, otherwise the phone
    /// choice, mapped through <see cref="BandPlanModeChoices"/>.</summary>
    internal static int BandPlanInitialModeIndex(string sliceMode)
    {
        var preferredMode = (sliceMode ?? "").StartsWith("CW", StringComparison.OrdinalIgnoreCase)
            ? Bands.Modes.CW
            : Bands.Modes.PhoneCW;
        return Array.IndexOf(BandPlanModeChoices, preferredMode);
    }

    /// <summary>
    /// Format a band-plan entry for the ShowBandsDialog result box.
    /// Frequencies in kHz, one division per line — screen-reader-friendly
    /// plain text, no tabs or columns.
    /// </summary>
    private static string FormatBandPlan(Bands.BandItem band)
    {
        // Fractional kilohertz exactly (repair round 1 of junk box batch 31):
        // 135.7 to 137.8, 5330.6 to 5333.4, 5351.5 to 5366.5, never truncated.
        static string KHz(ulong hz) => (hz / 1000m).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{band.Name}: {KHz(band.Low)} to {KHz(band.High)} kilohertz");
        if (band.Divisions != null)
        {
            foreach (var d in band.Divisions)
            {
                var line = new System.Text.StringBuilder();
                line.Append($"{KHz(d.Low)} to {KHz(d.High)}");
                // Proper class and mode names (#1312), never the enum's own
                // ("technition", "PhoneCW", "RTTYData").
                if (d.License != null && d.License.Length > 0)
                    line.Append(": " + string.Join(", ", d.License.Select(FreqOutHandlers.FormatLicense)));
                if (d.Mode != null && d.Mode.Length > 0)
                    line.Append(" - " + string.Join(", ", d.Mode.Select(FreqOutHandlers.FormatMode)));
                sb.AppendLine(line.ToString());
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Show the Feature Availability tab of the RadioInfo dialog.
    /// QB Track L: the delegate is wired in MainWindow.OnRadioStarted; if it
    /// is somehow still null, say so — a menu item must never go silent.
    /// </summary>
    private void ShowFeatureAvailability()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        if (Rig.ShowRadioInfoDialog == null)
        {
            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.radio_info.not_available"));
            return;
        }
        Rig.ShowRadioInfoDialog((int)Dialogs.RadioInfoTab.FeatureAvailability);
    }

    /// <summary>
    /// Show the Manage Profiles dialog.
    /// </summary>
    private void ShowManageProfilesDialog()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        new Dialogs.ProfileDialog(ProfileCallbacks()).ShowDialog();
    }

    /// <summary>The question before a profile is deleted, by its name and its kind; true is Yes. A test answers it in the window's place.</summary>
    internal static Func<string, Radios.ProfileTypes, bool> ConfirmProfileDelete { get; set; } = AskProfileDelete;

    /// <summary>
    /// #1557, in the shape of the microphone setup's delete: Yes is never the
    /// default, and Escape is No.
    /// </summary>
    private static bool AskProfileDelete(string name, Radios.ProfileTypes kind) =>
        new Dialogs.ConfirmActionDialog(
            Radios.Lexicon.Get("settings.profile.delete_title"),
            ProfileDeleteBody(name, kind),
            question: Radios.Lexicon.Get("audio.micprofile.delete_question"),
            yesLabel: Radios.Lexicon.Get("audio.micprofile.delete_yes_label")).ShowDialog() == true;

    /// <summary>What the question says. It names the kind, because a global, a transmit and a microphone profile can share one name.</summary>
    internal static string ProfileDeleteBody(string name, Radios.ProfileTypes kind) =>
        Radios.Lexicon.Get("settings.profile.delete_body_with_kind",
            ("kind", Radios.ProfileReporter.SpokenKind(kind)), ("profile", name));

    /// <summary>What each button of the Profiles window does. Apart from the window, so a test drives it with none.</summary>
    private Dialogs.ProfileDialogCallbacks ProfileCallbacks() =>
        new Dialogs.ProfileDialogCallbacks
        {
            GetDisplayItems = () =>
            {
                var items = new List<Dialogs.ProfileDisplayItem>();
                var types = new[] {
                    Radios.ProfileTypes.global,
                    Radios.ProfileTypes.tx,
                    Radios.ProfileTypes.mic
                };
                // The operator's own list, PLUS whatever the radio itself is
                // carrying that the operator has never adopted. Only the first
                // half was shown until Sprint 32 Track H, which meant a profile
                // created in another client was invisible here — and, worse,
                // that the uniqueness check on Add could not see it, so adding a
                // name the radio already used looked fine and then Save
                // overwrote the radio's profile without a word.
                foreach (var ptype in types)
                {
                    var profiles = Rig.GetProfilesByType(ptype);
                    if (profiles == null) continue;
                    foreach (var p in profiles)
                    {
                        string suffix = p.Default ? " (default)" : "";
                        string typeLabel = ptype.ToString().ToUpperInvariant();
                        items.Add(new Dialogs.ProfileDisplayItem
                        {
                            DisplayText = $"[{typeLabel}] {p.Name}{suffix}",
                            ProfileData = p
                        });
                    }
                }
                foreach (var p in RigOnlyProfiles())
                {
                    string typeLabel = p.ProfileType.ToString().ToUpperInvariant();
                    items.Add(new Dialogs.ProfileDisplayItem
                    {
                        DisplayText = $"[{typeLabel}] {p.Name} (on radio)",
                        ProfileData = p
                    });
                }
                return items;
            },
            GetProfileTypeNames = () => new[] { "Global", "TX", "MIC" },
            GetProfileNamesByType = (typeIndex) =>
            {
                var ptype = ProfileTypeFromIndex(typeIndex);
                // Both halves, for the reason in GetDisplayItems: a uniqueness
                // check that cannot see the radio's own profiles is not a
                // uniqueness check.
                var mine = Rig.GetProfilesByType(ptype)?.Select(p => p.Name)
                           ?? Enumerable.Empty<string>();
                var onRadio = RigOnlyProfiles()
                    .Where(p => p.ProfileType == ptype)
                    .Select(p => p.Name);
                return mine.Concat(onRadio);
            },
            OnAdd = (result) =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                var ptype = ProfileTypeFromIndex(result.ProfileTypeIndex);
                var profile = new Radios.Profile_t(result.Name, ptype, result.IsDefault);
                // Adds the NAME to the operator's list. Nothing is written to
                // the radio here — the dialog's Save button is the radio-side
                // write, and keeping the two separate is what makes "add a
                // global profile, then save it" the Save As that was missing
                // without ever letting a typo land on somebody's rig.
                if (Rig.AddOperatorProfile(profile))
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.added", ("profile", profile.Name)));
                else
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.add_failed", ("profile", profile.Name)));
            },
            OnUpdate = (originalData, result) =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                if (originalData is not Radios.Profile_t original)
                {
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.invalid_data"));
                    return;
                }
                var ptype = ProfileTypeFromIndex(result.ProfileTypeIndex);
                var replacement = new Radios.Profile_t(result.Name, ptype, result.IsDefault);
                if (Rig.UpdateOperatorProfile(original, replacement))
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.updated", ("profile", replacement.Name)));
                else
                    SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.update_failed", ("profile", original.Name)));
            },
            OnDelete = (profileData) =>
            {
                if (Rig == null) { SpeakNoRadio(); return null; }
                if (profileData is Radios.Profile_t profile)
                {
                    // #486: a refusal is not a failure. When the change-nothing
                    // guard declines, it has ALREADY spoken (naming the setting
                    // and the route); returning an error string here would
                    // overwrite that with a generic one and send the operator
                    // to a bug report instead of to Settings. Only a genuine
                    // failure returns a message.
                    // #1557: what will be refused is refused before the
                    // question, the profile loaded now among it; and gone is
                    // said only on Done, after a radio or local removal.
                    var rig = Rig;
                    string name = profile.Name;
                    var kind = profile.ProfileType;
                    switch (rig.DeleteProfileGuarded(profile, confirm: () => ConfirmProfileDelete(name, kind)))
                    {
                        case Radios.GuardedOutcome.Skipped:
                            return Radios.Lexicon.Get("settings.profile.cannot_delete_current");
                        case Radios.GuardedOutcome.Done:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.deleted", ("profile", name)));
                            return null;
                        case Radios.GuardedOutcome.Refused:
                            return null;
                        default:
                            return Radios.Lexicon.Get("settings.profile.delete_failed",
                                ("profile", name));
                    }
                }
                return Radios.Lexicon.Get("settings.profile.invalid_data");
            },
            OnSelect = (profileData) =>
            {
                if (Rig == null) { SpeakNoRadio(); return null; }
                if (profileData is Radios.Profile_t profile)
                {
                    // #486, the exact case Noel hit: the guard refused, spoke
                    // its explanation, and then a generic could-not-select
                    // message won and sent him to a bug report.
                    switch (Rig.SelectProfileGuarded(profile))
                    {
                        case Radios.GuardedOutcome.Done:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.selected",
                                ("profile", profile.Name)));
                            return null;
                        case Radios.GuardedOutcome.Refused:
                            // The guard already spoke; say nothing more.
                            return null;
                        case Radios.GuardedOutcome.Skipped:
                            // The radio does not have it (#578); nothing was sent.
                            return Radios.Lexicon.Get("settings.profile.must_select_global_on_radio");
                        default:
                            return Radios.Lexicon.Get("settings.profile.select_failed",
                                ("profile", profile.Name));
                    }
                }
                return Radios.Lexicon.Get("settings.profile.invalid_data");
            },
            OnSave = (profileData) =>
            {
                if (Rig == null) { SpeakNoRadio(); return; }
                if (profileData is Radios.Profile_t profile)
                {
                    // #777, and the #486 shape before it: the save refuses for
                    // the change-nothing hold and for a radio that is not
                    // declared the operator's, and it has ALREADY spoken the
                    // reason when it does — say nothing more. Until #777 the
                    // receipt was spoken unconditionally, so a refusal was
                    // heard and then overwritten by "saved" for a save that
                    // never went out. And a save whose command did not go out
                    // within its bound is a failure the operator must hear,
                    // not a silence (round two, Codex B3).
                    switch (Rig.SaveProfileGuarded(profile, immediately: true))
                    {
                        case Radios.GuardedOutcome.Done:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.saved", ("profile", profile.Name)));
                            break;
                        case Radios.GuardedOutcome.Refused:
                            break;
                        default:
                            SpeakAfterMenuClose(Radios.Lexicon.Get("settings.profile.save_not_sent", ("profile", profile.Name)),
                                Radios.VerbosityLevel.Critical);
                            break;
                    }
                }
            },
            IsGlobalProfile = (profileData) =>
                profileData is Radios.Profile_t p && p.ProfileType == Radios.ProfileTypes.global,
            GetProfileEditData = (profileData) =>
            {
                if (profileData is Radios.Profile_t p)
                {
                    int typeIndex = p.ProfileType switch
                    {
                        Radios.ProfileTypes.global => 0,
                        Radios.ProfileTypes.tx => 1,
                        Radios.ProfileTypes.mic => 2,
                        _ => 0
                    };
                    return (p.Name, typeIndex, p.Default);
                }
                return ("", 0, false);
            }
        };

    /// <summary>
    /// Radio ▸ Save Station Setup to Radio — the one-step answer to "how do I
    /// make this stick", beside the radio's profiles, which is what it writes.
    /// </summary>
    /// <remarks>
    /// <para>This CONFIRMS rather than just doing it, and the confirmation is
    /// not ceremony. The operator has no other way to learn which global
    /// profile the radio currently has loaded — that name appears in no status
    /// line and no announcement — so the prompt is the only surface that
    /// answers "into what?" before the write happens rather than after. It also
    /// carries the scope correction: an operator who arrived here after
    /// releasing one slice is about to store the entire station.</para>
    ///
    /// <para>The explanation can be hidden with "don't show again"
    /// (<c>AdvisoryKeys.StationSaveExplanation</c>, #776, junk box batch 8).
    /// Hidden, the save happens at once and its receipt, which names the
    /// target profile, is still said, so the profile is never left unnamed;
    /// both guards still run first; and Silenced Messages brings the
    /// explanation back. Per Windows user for now, like every "don't show
    /// again" (#1073 moves them all to per operator).</para>
    ///
    /// <para>The refusal path speaks the blocker instead of greying the item
    /// out. Settings are intents: the operator asked a reasonable question and
    /// deserves the reason, and "another operator is connected" is information
    /// they very much want, not a reason to go quiet.</para>
    /// </remarks>
    private void SaveStationSetupFromMenu()
    {
        if (Rig == null) { SpeakNoRadio(); return; }
        var rig = Rig;
        var (sentence, level) = StationSaveFlow(
            rig.StationLayoutSaveBlocker,
            () => rig.CurrentGlobalProfileName,
            () => Radios.AdvisorySuppression.IsSuppressed(Radios.AdvisoryKeys.StationSaveExplanation),
            ConfirmStationSave,
            rig.SaveCurrentStationLayout);
        SpeakAfterMenuClose(sentence, level);
    }

    /// <summary>
    /// Saving the station to the radio, in order (#776): the guard first, then
    /// the explanation unless the operator has hidden it, then the save, which
    /// asks the ownership guard again at the write (#777). Returns what to say
    /// and at what level. Pure of windows, so a test drives every branch.
    /// </summary>
    /// <remarks>
    /// <b>Both guards stay ahead of the explanation, hidden or not.</b>
    /// <see cref="Radios.FlexBase.StationLayoutSaveBlocker"/> refuses a radio
    /// that is not the operator's, or another operator present, before
    /// anything is shown, and <see cref="Radios.FlexBase.SaveCurrentStationLayout"/>
    /// asks it again. So hiding the explanation can only ever skip it on the
    /// operator's own radio, and the receipt is still said: the receipt is not
    /// the warning (ruled by Noel 2026-10-19).
    /// </remarks>
    internal static (string Sentence, Radios.VerbosityLevel Level) StationSaveFlow(
        Func<string?> blocker,
        Func<string?> profileName,
        Func<bool> explanationHidden,
        Func<string?, bool> confirm,
        Func<string?> save)
    {
        string? refused = blocker();
        if (refused != null) return (refused, Radios.VerbosityLevel.Critical);

        string? name = profileName();
        if (explanationHidden())
        {
            Tracing.TraceLine("SaveStationSetup: the explanation is hidden (don't show again); saving at once", TraceLevel.Info);
        }
        else if (!confirm(name))
        {
            return (Radios.Lexicon.Get("settings.station_layout.nothing_saved"), Radios.VerbosityLevel.Terse);
        }

        string? error = save();
        return (error ?? Radios.Lexicon.Get("settings.station_layout.saved", ("profileName", name)),
            Radios.VerbosityLevel.Critical);
    }

    /// <summary>
    /// The explanation before the save, with its "don't show this again"
    /// (#776). The shared question box is unchanged; only this caller passes
    /// it a key. Hiding is honoured on Yes only, the dialog's own rule.
    /// </summary>
    private static bool ConfirmStationSave(string? profileName)
    {
        // ── APPROVED BY NOEL, 2026-08-20 (Sprint 33 Track K) ──
        // THIS ROUTE CARRIES THE SHARED-STATE SENTENCE and the disconnect offer
        // does not. That split is deliberate: the disconnect prompt interrupts
        // someone who is already leaving, so it earns only what prevents a
        // mistake, while this is a menu item the operator deliberately chose and
        // has room to explain properly. If the sentence is ever removed from
        // here it has to go back there — the two were traded against each other.
        //
        // "what you changed" rather than "the slice you changed": several slices
        // may have moved, or one may have been released.
        //
        // An explicit noLabel, because the default "No" does not say what
        // happens. "Don't save" states the outcome, matching the disconnect
        // prompt's "Disconnect without saving".
        var confirm = new Dialogs.ConfirmActionDialog(
            Radios.Lexicon.Get("settings.station_layout.menu_title"),
            Radios.Lexicon.Get("settings.station_layout.menu_body",
                ("profileName", profileName)),
            warnings: new[]
            {
                Radios.Lexicon.Get("settings.station_layout.menu_warning_scope"),
                Radios.Lexicon.Get("settings.station_layout.menu_warning_shared",
                    ("profileName", profileName))
            },
            question: Radios.Lexicon.Get("settings.station_layout.menu_question",
                ("profileName", profileName)),
            yesLabel: Radios.Lexicon.Get("settings.station_layout.menu_yes_label"),
            noLabel: Radios.Lexicon.Get("settings.station_layout.menu_no_label"),
            suppressKey: Radios.AdvisoryKeys.StationSaveExplanation);

        return confirm.ShowDialog() == true;
    }

    /// <summary>
    /// Offer to save the station layout on the way out, when the operator has
    /// turned that on and there is genuinely something to ask about.
    /// </summary>
    /// <remarks>
    /// <para>Silent and instant in every case but one: <see
    /// cref="Radios.FlexBase.ShouldOfferStationLayoutSave"/> is false unless
    /// the setting is on, the operator changed the slice set or a
    /// radio-persisted setting this session (#225 widened the trigger past
    /// slices), the radio is theirs, and they are the only operator on it. A
    /// disconnect where any of that fails looks exactly like it did before
    /// this shipped.
    /// </para>
    ///
    /// <para>No is a real answer and is honoured without argument — no second
    /// prompt, no "are you sure". The operator disconnecting is not asking to
    /// negotiate.</para>
    /// </remarks>
    private void OfferStationSaveBeforeDisconnect(Radios.FlexBase? rig)
    {
        if (rig == null) return;

        bool shouldOffer;
        try { shouldOffer = rig.ShouldOfferStationLayoutSave(); }
        catch { return; }   // an offer must never be able to block a disconnect
        if (!shouldOffer) return;

        string profileName = rig.CurrentGlobalProfileName;

        // ── APPROVED BY NOEL, 2026-08-20 (Sprint 33 Track K) ──
        // Two changes from the draft, both his.
        //
        // "slice settings or frequencies" rather than "the slices" — the offer
        // fires on any slice-set change including a release, so naming what
        // actually changed is truer than naming the objects.
        //
        // THE SHARED-STATE WARNING WAS CUT FROM THIS PROMPT and kept on the
        // menu route only. It is factually correct — a global profile is
        // station state, and everyone who connects does get it — but this offer
        // is gated on the radio being the operator's OWN, so the audience is
        // other people using their radio, which for most operators is nobody.
        // A disconnect prompt interrupts someone who is already leaving, so it
        // earns only the sentence that prevents a mistake. The menu item is a
        // deliberate act with room for the fuller explanation, and keeps it.
        //
        // Also dropped: "to keep the station from losing settings". The station
        // never had them, so nothing is being lost.
        var confirm = new Dialogs.ConfirmActionDialog(
            Radios.Lexicon.Get("settings.station_layout.disconnect_title"),
            Radios.Lexicon.Get("settings.station_layout.disconnect_body",
                ("profileName", profileName)),
            warnings: new[]
            {
                Radios.Lexicon.Get("settings.station_layout.disconnect_warning",
                    ("profileName", profileName))
            },
            question: Radios.Lexicon.Get("settings.station_layout.disconnect_question",
                ("profileName", profileName)),
            yesLabel: Radios.Lexicon.Get("settings.station_layout.disconnect_yes_label"),
            noLabel: Radios.Lexicon.Get("settings.station_layout.disconnect_no_label"),
            // #759: a box to stop the question, and Settings is the way back.
            // The question is off by default (it is #499's fallback), so only
            // an operator who turned it on sees this, and may want it off again
            // from here. The help names the route, which is Notifications - not
            // Radio, which is where both Noel and the orchestrator first
            // assumed it lived.
            stopAskingLabel: Radios.Lexicon.Get("settings.station_layout.disconnect_stop_asking_label"),
            stopAskingHelp: Radios.Lexicon.Get("settings.station_layout.disconnect_stop_asking_help"));

        bool? answer = confirm.ShowDialog();

        // Before the answer is acted on, so "stop asking" holds whichever
        // button carried it, and before the disconnect, so a later whole save
        // of the live config cannot write the old value back.
        if (confirm.StopAskingChosen)
        {
            try
            {
                AudioOutputConfig.RecordStationSaveOfferTurnedOff(_window.CurrentAudioConfig,
                    _window.OpenParms?.ConfigDirectory ?? Radios.RadioConfig.AppDataRoot);
            }
            catch (Exception ex)
            {
                // An offer must never be able to block a disconnect.
                Tracing.TraceLine("OfferStationSaveBeforeDisconnect: could not record stop-asking: "
                    + ex.Message, TraceLevel.Warning);
            }
        }

        if (answer != true) return;

        var error = rig.SaveCurrentStationLayout();
        SpeakAfterMenuClose(
            error ?? Radios.Lexicon.Get("settings.station_layout.saved",
                ("profileName", profileName)),
            Radios.VerbosityLevel.Critical);
    }

    /// <summary>
    /// The profiles the radio itself is carrying that are not in the operator's
    /// own list. Display profiles are excluded because the dialog offers no way
    /// to act on them. Never null.
    /// </summary>
    private List<Radios.Profile_t> RigOnlyProfiles()
    {
        if (Rig == null) return new List<Radios.Profile_t>();
        try
        {
            var all = Rig.GetRigProfiles(Rig.Callouts?.Profiles);
            if (all == null) return new List<Radios.Profile_t>();
            return all
                .Where(p => p.ProfileType != Radios.ProfileTypes.display)
                .ToList();
        }
        catch (Exception ex)
        {
            // Reading the radio's profile lists must never be able to stop the
            // dialog opening — the operator's own list is still useful.
            Tracing.TraceLine($"RigOnlyProfiles: {ex.Message}", TraceLevel.Warning);
            return new List<Radios.Profile_t>();
        }
    }

    private static Radios.ProfileTypes ProfileTypeFromIndex(int typeIndex) => typeIndex switch
    {
        0 => Radios.ProfileTypes.global,
        1 => Radios.ProfileTypes.tx,
        2 => Radios.ProfileTypes.mic,
        _ => Radios.ProfileTypes.global
    };

    #endregion
}
