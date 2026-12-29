using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using JJTrace;
using Radios;
using WinFormsKeys = System.Windows.Forms.Keys;

namespace JJFlexWpf
{
    /// <summary>What a system-wide key does now, as the lists of keys say it (#1618).</summary>
    internal enum SystemWideKeyState { InUse, NoKey, SwitchedOff, LeftToAnotherProgram }

    /// <summary>
    /// The keys that work while JJ Flexible does NOT have focus (#307): the
    /// JJ key, push to talk and the transmit lock, reached from a contest
    /// logger or any other program, and kept from that program.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The mechanism is a WH_KEYBOARD_LL hook, measured rather than
    /// chosen</b> (<c>tools/globalkeyprobe</c>, 2026-10-05): it fires with
    /// another process focused, it sees DOWN and UP and the ~30 ms repeat
    /// storm between them, and it can swallow — which <c>RegisterHotKey</c>
    /// cannot do and a key-state poll cannot do either. Swallowing is not
    /// optional: an unswallowed Space lands in the logger's entry field.
    /// </para>
    /// <para>
    /// <b>The hook lives on <see cref="KeyboardHookThread"/>, the third
    /// consumer after <see cref="HelpLauncher"/> and
    /// <see cref="CwCtrlInterrupt"/>, never on the UI thread (#402).</b>
    /// Windows delivers a low-level hook's callback through the pump of the
    /// thread that installed it, and a blocked installing thread stalls EVERY
    /// keystroke on the machine until LowLevelHooksTimeout, after which
    /// Windows silently removes the hook. For a blind operator whose screen
    /// reader is keyboard-driven that removes every route out; it happened
    /// three times on 2026-08-29. So the callback here decides in
    /// microseconds from a snapshot, posts its work to the UI dispatcher with
    /// <c>BeginInvoke</c>, and never waits on anything.
    /// </para>
    /// <para>
    /// <b>A missed key-up fails to UNKEYED.</b> The decision
    /// (<see cref="SystemWideKeyDecider"/>) matches a release by key code
    /// alone, because an operator lifts a modifier before the main key — the
    /// probe's second run logged 110 downs and ONE up for exactly that
    /// reason. Behind it, <see cref="SystemWidePttWatch"/> polls the
    /// operating system's own key state on a thread-pool timer while a hold
    /// is in flight, posts the release itself when no up edge ever came, and
    /// drops the carrier directly — the way <see cref="TransmitKillSwitch"/>
    /// does — when a posted release goes unhonoured because the UI thread is
    /// not processing it. #307 is explicit that this is the only binding in
    /// the product that puts RF on the air from another application.
    /// </para>
    /// <para>
    /// <b>The machine is released without a keystroke.</b> Teardown runs on
    /// the hook thread at shutdown and at process exit through
    /// <see cref="KeyboardHookThread"/>; an exception inside the callback
    /// marks the hook faulted, passes every later key straight through, and
    /// asks the hook thread to unhook. On both paths a hold in flight is
    /// unkeyed three ways at once (#698): the release is posted to the UI
    /// thread, the carrier is dropped directly without waiting, and the
    /// watch keeps the release in flight so its not-honoured verdict runs
    /// the full kill from the pool thread if the UI thread never processes
    /// the post. The probe that trapped the operator offered no exit that did
    /// not run through the keyboard it was eating; this one needs none.
    /// </para>
    /// <para>
    /// <b>The layer from another program times out; the in-window layer
    /// does not, on purpose.</b> Ruled by Noel 2026-10-05 (filed under #689):
    /// a layer opened from a logger and then forgotten would swallow that
    /// program's next keystroke, and nobody can see it happen. So the bare
    /// waiting state — JJ key pressed, nothing on screen, waiting for the
    /// second key, or waiting for H, slash or Escape after an unknown key —
    /// expires after <see cref="SystemWideLayerTimeout.TimeoutMs"/>; any key
    /// press restarts the clock; and while the key list or the key explorer
    /// is open (<see cref="KeyHelpSurfaces.IsOpen"/>) the clock is suspended
    /// and starts fresh when the surface closes, because a surface on screen
    /// cannot be forgotten and a timer under an operator reading it at a
    /// screen reader's pace is a trapdoor. Expiry says nothing: a layer that
    /// announces its own abandonment into another program is noise. It is
    /// traced.
    /// </para>
    /// <para>
    /// <b>Screen readers hooking the same chord.</b> Windows calls low-level
    /// hooks newest-first, so whichever of us installed later sees the key
    /// first; if the reader swallows it we never see it, and if we swallow it
    /// the reader never does. Neither side can tell the other it did so. That
    /// is why the dialog's conflict report ends with "press it": it is the
    /// only test that sees a hook-based owner.
    /// </para>
    /// </remarks>
    public static class SystemWideKeys
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LSHIFT = 0xA0;
        private const int VK_RSHIFT = 0xA1;
        private const uint LLKHF_INJECTED = 0x10;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static LowLevelKeyboardProc? _hookProc;   // held so the unmanaged side keeps a live target
        private static IntPtr _hookHandle = IntPtr.Zero;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        // ── state ────────────────────────────────────────────────────────

        /// <summary>
        /// Guards the decider and the watch. Both are touched from the hook
        /// thread and from the watch timer's pool thread; every hold is a
        /// handful of comparisons.
        /// </summary>
        private static readonly object _gate = new object();
        private static readonly SystemWideKeyDecider _decider = new SystemWideKeyDecider();
        private static readonly BareControlGestures _bareGestures = new BareControlGestures();
        private static readonly SystemWidePttWatch _watch = new SystemWidePttWatch();

        /// <summary>
        /// The clock the watch reads, and only the watch (#1271, repair round
        /// 2): its fifteen-minute ceiling on a held key and its grace for a
        /// release not honoured bound how long we transmit, so time asleep
        /// counts, as it did on .NET 10. The poll runs every
        /// <see cref="SystemWidePttWatch.PollMs"/> ms, so its first poll after
        /// a wake sees the time asleep. The layer's timeout and the bare
        /// Control gestures stay on <see cref="Environment.TickCount64"/>: they
        /// bound no transmission, and a bare Control's time is compared with
        /// the check's countdown, which stamps that clock
        /// (CheckYourAudioDialog.Countdown.cs), so the two move together or
        /// not at all. Every stamp the watch is given comes from here.
        /// Replaced by tests.
        /// </summary>
        internal static Func<long> WatchClockMs { get; set; } = SleepInclusiveClock.NowMs;

        /// <summary>
        /// The clock on the layer's bare waiting state (Noel, 2026-10-05:
        /// it times out, every key press resets it, and the explorer
        /// suspends it). Host-clocked like the watch, polled by the same
        /// pool timer, and guarded by the same lock.
        /// </summary>
        private static readonly SystemWideLayerTimeout _layer = new SystemWideLayerTimeout();
        private static System.Threading.Timer? _watchTimer;
        private static bool _watchRunning;

        private static volatile SystemWideKeySet _current = SystemWideKeySet.Off;
        private static Dispatcher? _ui;
        private static bool _installPosted;
        private static volatile bool _faulted;
        private static readonly int _ownPid = Environment.ProcessId;

        /// <summary>The chords in force right now.</summary>
        public static SystemWideKeySet Current => _current;

        /// <summary>True once the hook is actually installed (set on the hook thread).</summary>
        public static bool Installed => _hookHandle != IntPtr.Zero;

        /// <summary>
        /// True from the first moment the hook was installed, for the rest of
        /// the process, through any fault or unhook. A window deciding a key
        /// gesture by itself may do so only while this is false: once a hook
        /// has run, it may have swallowed a key the window never saw (#835).
        /// </summary>
        public static bool EverInstalled => _everInstalled;
        private static volatile bool _everInstalled;

        /// <summary>
        /// The hook has seen a key this session, and <see cref="LastKeyTime"/>
        /// is the Windows stamp of the latest. A window asks these whether the
        /// hook saw any key of a press it is deciding (#835, Codex round 4
        /// follow-up): a hook that faulted, was unhooked, or was removed by
        /// Windows sees nothing, and then the window may decide for itself.
        /// </summary>
        public static bool EverSawAKey => _everSawAKey;
        private static volatile bool _everSawAKey;

        /// <summary>The Windows time stamp (<c>KBDLLHOOKSTRUCT.time</c>) of the last key edge the hook saw.</summary>
        public static uint LastKeyTime => unchecked((uint)System.Threading.Volatile.Read(ref _lastKeyTime));
        private static int _lastKeyTime;

        /// <summary>
        /// The hook has seen a Control press this session, and
        /// <see cref="LastControlDownTime"/> is the Windows stamp of the latest.
        /// A window's Control press carrying that same stamp is the press the
        /// hook saw (Codex round 1030, F1), whatever stamp an injector supplied.
        /// </summary>
        public static bool EverSawControlDown => _everSawControlDown;
        private static volatile bool _everSawControlDown;

        /// <summary>The Windows stamp of the last Control press the hook saw.</summary>
        public static uint LastControlDownTime => unchecked((uint)System.Threading.Volatile.Read(ref _lastControlDownTime));
        private static int _lastControlDownTime;

        /// <summary>
        /// A bare Control (pressed and released with no other key, the hook's
        /// swallowed keys included) was just released, anywhere (#835). Raised
        /// on the UI dispatcher. Check your audio's countdown skip listens; it
        /// decides for itself whether the press was in its window and during
        /// its count. Decided here because only the hook sees every key edge in
        /// order (see <see cref="BareControlGestures"/>).
        /// </summary>
        public static event Action<BareControlRelease>? BareControlReleased;

        // ── what the host wires. All run on the UI dispatcher. ───────────

        /// <summary>The live PTT safety controller, or null when no radio is powered.</summary>
        public static Func<PttSafetyController?>? PttControllerSource { get; set; }

        /// <summary>
        /// A push-to-talk edge, true for down and false for up, fed into the
        /// SAME pipeline the in-window Ctrl+Space uses — repeat guard, JAWS
        /// absorber, controller — so there is one PTT path with two doors.
        /// </summary>
        public static Action<bool>? PttEdge { get; set; }

        /// <summary>The transmit lock toggle, as Shift+Space does it inside the window.</summary>
        public static Action? ToggleLock { get; set; }

        /// <summary>The system-wide JJ key went down: play the tone and say the word, as Ctrl+J does.</summary>
        public static Action? LeaderArmed { get; set; }

        /// <summary>Escape while the layer waited: close it as the in-window Escape does.</summary>
        public static Action? LeaderCancelled { get; set; }

        /// <summary>
        /// Escape before a layer asked for from another program had its window.
        /// What was transmitting has been stopped by then.
        /// </summary>
        public static Action<SystemWideLayerRequest>? LayerCalledOff { get; set; }

        /// <summary>
        /// The key after the JJ key, with its modifiers, whether another
        /// program had the keyboard when it was pressed, and, when it opens a
        /// layer from there, the request that goes with the keys held for it.
        /// </summary>
        public static Action<WinFormsKeys, bool, SystemWideLayerRequest?>? LeaderKey { get; set; }

        /// <summary>The help-armed layer was let go by a key that was not H, slash or Escape.</summary>
        public static Action? LeaderHelpLetGo { get; set; }

        // ── install and configure ────────────────────────────────────────

        /// <summary>
        /// Install the hook, once, from anywhere. The actual
        /// <c>SetWindowsHookEx</c> runs on <see cref="KeyboardHookThread"/>'s
        /// pump; this only hands it over. The host's delegates may be set
        /// before or after.
        /// </summary>
        /// <param name="set">The chords to honour from the first keystroke.</param>
        /// <param name="ui">The dispatcher every action is posted to.</param>
        public static void Install(SystemWideKeySet set, Dispatcher ui)
        {
            _ui = ui ?? throw new ArgumentNullException(nameof(ui));
            Apply(set);

            if (_installPosted)
                return;
            _installPosted = true;

            KeyboardHookThread.InstallHook(
                "SystemWideKeys (JJ key, push to talk and transmit lock from any program)",
                installOnHookThread: InstallOnHookThread,
                unhookOnHookThread: UnhookOnHookThread);
        }

        /// <summary>Asks Windows about one chord. The shipped one is <see cref="HotkeyOwnershipProbe.Probe"/>.</summary>
        internal delegate HotkeyOwnershipProbe.Verdict AskOwner(WinFormsKeys chord, out int win32Error);

        /// <summary>How the host asks Windows, from the start on. Null while no host has asked: then nothing is.</summary>
        private static volatile AskOwner? _ask;

        /// <summary>The operator's own set, before any key is left to another program. Null until a host has one.</summary>
        private static volatile SystemWideKeySet? _wanted;

        /// <summary>The keys left to another program at this start, or when put back to the default since, for this run only. Never saved.</summary>
        private static volatile SystemWideRole[] _leftAtStart = Array.Empty<SystemWideRole>();

        /// <summary>The same keys, less any the operator has changed or switched off since: what there is to tell.</summary>
        private static volatile SystemWideRole[] _leftToTell = Array.Empty<SystemWideRole>();
        private static int _leftNoticeTaken;

        /// <summary>
        /// At start, once: a key still at its default that another program has
        /// already reserved with Windows is left to that program for this run
        /// (#1578; an operator's JAWS start key). A key the operator chose is
        /// theirs, our default included (#1598), because the check at choosing
        /// told them, so it is not asked about. When Windows cannot say, nothing changes. A second copy of
        /// this program takes its keys with a hook, which Windows does not
        /// report, so it never looks like another program here.
        /// </summary>
        /// <returns>The set to put in force. The operator's file is not touched.</returns>
        internal static SystemWideKeySet LeaveTakenKeys(SystemWideKeySet set, AskOwner ask)
        {
            _ask = ask;
            _wanted = set;
            var left = Array.FindAll(SystemWideKeySet.AllRoles, role => IsAskedAbout(set, role) && IsTaken(set.For(role), role, ask, "at start"));
            _leftAtStart = _leftToTell = left;
            System.Threading.Volatile.Write(ref _leftNoticeTaken, 0);
            return WithoutKeysLeftAtStart(set);
        }

        /// <summary>On, and at a default nobody chose: a key this program may only have if no other has it.</summary>
        private static bool IsAskedAbout(SystemWideKeySet set, SystemWideRole role) => set.IsOn(role) && IsUnchosenDefault(set, role);

        /// <summary>Whether Windows says that another program has reserved this key. When it cannot say, no.</summary>
        private static bool IsTaken(WinFormsKeys chord, SystemWideRole role, AskOwner ask, string when)
        {
            HotkeyOwnershipProbe.Verdict verdict;
            int error = 0;
            try { verdict = ask(chord, out error); }
            catch (Exception ex)
            {
                verdict = HotkeyOwnershipProbe.Verdict.CouldNotCheck;
                Tracing.TraceLine("SystemWideKeys: asking about " + Describe(chord) + " failed: " + ex.Message, TraceLevel.Warning);
            }
            bool taken = verdict == HotkeyOwnershipProbe.Verdict.OwnedByAnotherProgram;
            Tracing.TraceLine("SystemWideKeys: " + when + " Windows says " + verdict + " for " + Describe(chord)
                + " (" + role + (error != 0 ? ", error " + error : "") + ")"
                + (taken ? "; left to the other program for this run" : ""), TraceLevel.Info);
            return taken;
        }

        /// <summary>Still at its default, and nobody chose that default on purpose.</summary>
        private static bool IsUnchosenDefault(SystemWideKeySet set, SystemWideRole role) =>
            set.For(role) == SystemWideKeySet.Defaults.For(role) && !set.IsChosen(role);

        /// <summary>
        /// Whether <paramref name="set"/>, put in force now, would leave this
        /// role's key to the other program that had it at start. Its row and the
        /// saved sentence then must not say that it works (#1598).
        /// </summary>
        internal static bool StaysLeft(SystemWideKeySet set, SystemWideRole role) =>
            Array.IndexOf(_leftAtStart, role) >= 0 && IsUnchosenDefault(set, role);

        /// <summary>
        /// <paramref name="set"/> less any key left at start and still at its
        /// default: changing another key in Settings must not take it back. One
        /// the operator has chosen since is theirs.
        /// </summary>
        internal static SystemWideKeySet WithoutKeysLeftAtStart(SystemWideKeySet set)
        {
            foreach (var role in _leftAtStart)
                if (StaysLeft(set, role))
                    set = set.With(role, WinFormsKeys.None);
            return set;
        }

        /// <summary>
        /// Put the operator's own choice in force, from Settings: a key left at
        /// start and still at its default stays left, and one they have changed
        /// or switched off is no longer told of. One that comes back to its
        /// default here, or is switched on there, was not asked about at start,
        /// so it is now, and left if another program has it (#1618).
        /// </summary>
        internal static void ApplyChosen(SystemWideKeySet set)
        {
            var before = _wanted;
            _wanted = set;
            if (_ask is { } ask)
                _leftAtStart = _leftAtStart.Concat(SystemWideKeySet.AllRoles.Where(role =>
                    IsAskedAbout(set, role) && !(before != null && IsAskedAbout(before, role)) && Array.IndexOf(_leftAtStart, role) < 0
                    && IsTaken(set.For(role), role, ask, "for Settings"))).ToArray();
            _leftToTell = Array.FindAll(_leftToTell, role => set.IsOn(role) && StaysLeft(set, role));
            Apply(WithoutKeysLeftAtStart(set));
        }

        /// <summary>
        /// The key for a role and whether it works, for the lists that name it
        /// (#1618). Before any host has a set, as in a tool that only reads the
        /// lists, the default.
        /// </summary>
        internal static (WinFormsKeys Chord, SystemWideKeyState State) StateOf(SystemWideRole role)
        {
            if (_wanted is not { } wanted) return (SystemWideKeySet.Defaults.For(role), SystemWideKeyState.InUse);
            var inForce = _current;
            var chord = inForce.For(role);
            if (chord == WinFormsKeys.None && StaysLeft(wanted, role))
                (chord, inForce) = (wanted.For(role), wanted);
            else if (chord != WinFormsKeys.None && inForce.IsOn(role))
                return (chord, SystemWideKeyState.InUse);
            if (chord == WinFormsKeys.None) return (chord, SystemWideKeyState.NoKey);
            return (chord, inForce.IsOn(role) ? SystemWideKeyState.LeftToAnotherProgram : SystemWideKeyState.SwitchedOff);
        }

        /// <summary>What to tell the operator about the keys left at start, as it stands now. Null when there is nothing.</summary>
        internal static string? LeftNotice()
        {
            var roles = _leftToTell;
            if (roles.Length == 0) return null;
            var said = new List<string>();
            foreach (var role in roles)
                said.Add(Lexicon.Get("settings.systemwide_keys.left_at_start",
                    ("chord", KeyManifest.FormatKey(SystemWideKeySet.Defaults.For(role))), ("role", RoleName(role))));
            said.Add(Lexicon.Get("settings.systemwide_keys.left_at_start_where"));
            return string.Join(" ", said);
        }

        /// <summary><see cref="LeftNotice"/>, handed over once a launch, then null.</summary>
        internal static string? TakeLeftNotice() =>
            LeftNotice() is { } notice && System.Threading.Interlocked.Exchange(ref _leftNoticeTaken, 1) == 0 ? notice : null;

        /// <summary>
        /// Put a new set of chords in force. Live, from the dialog's OK; a
        /// hold in flight keeps its key code so its release still matches.
        /// Also publishes the chords to the Hotkey Editor's reserved-key
        /// check, so an in-app command cannot be bound to a key the hook
        /// would eat before it arrived.
        /// </summary>
        public static void Apply(SystemWideKeySet set)
        {
            set ??= SystemWideKeySet.Off;
            _current = set;
            lock (_gate)
            {
                _decider.Set = set;
            }
            KeyInventory.SystemWideReservation = ReservationFor;
            Tracing.TraceLine("SystemWideKeys: " + (set.Enabled ? "on" : "off")
                + "; leader " + Describe(set.Leader) + (set.LeaderEnabled ? "" : " (switched off)")
                + ", push to talk " + Describe(set.PushToTalk) + (set.TransmitKeysEnabled ? "" : " (switched off)")
                + ", transmit lock " + Describe(set.TransmitLock) + (set.TransmitKeysEnabled ? "" : " (switched off)"),
                TraceLevel.Info);
        }

        private static string Describe(WinFormsKeys k) =>
            k == WinFormsKeys.None ? "unassigned" : KeyManifest.FormatKey(k);

        private static string? ReservationFor(WinFormsKeys k)
        {
            var set = _current.AsHonoured();   // a switched-off role reserves nothing
            if (!set.Enabled) return null;
            var role = set.RoleOf(k);
            if (role == null) return null;
            return Lexicon.Get("settings.systemwide_keys.reserved_in_app", ("role", RoleName(role.Value)));
        }

        /// <summary>The operator-facing name of a role, from the lexicon.</summary>
        public static string RoleName(SystemWideRole role) => role switch
        {
            SystemWideRole.Leader => Lexicon.Get("settings.systemwide_keys.role.leader"),
            SystemWideRole.PushToTalk => Lexicon.Get("settings.systemwide_keys.role.push_to_talk"),
            _ => Lexicon.Get("settings.systemwide_keys.role.transmit_lock"),
        };

        /// <summary>
        /// The in-app layer answered an unknown key and is waiting for H, the
        /// slash key or Escape (#303). Called from the UI thread after the
        /// second key has been dispatched, so the hook claims exactly those
        /// three next and lets anything else go — the in-window behaviour.
        /// </summary>
        public static void NoteHelpArmed(bool armed) => NoteHelpArmed(armed, WinFormsKeys.None);

        /// <summary>
        /// The same, after a near miss (#693): the layer also waits for the
        /// chord the near miss named, so the hook claims that chord too.
        /// </summary>
        public static void NoteHelpArmed(bool armed, WinFormsKeys nearMissChord) =>
            NoteHelpArmed(armed, nearMissChord, WinFormsKeys.None);

        /// <summary>
        /// The same, after a near miss that named TWO chords (#835 fix round:
        /// a bare letter with both a Ctrl and an Alt chord), so the hook claims
        /// both, from another program as in the window.
        /// </summary>
        public static void NoteHelpArmed(bool armed, WinFormsKeys nearMissChord, WinFormsKeys secondChord)
        {
            lock (_gate)
            {
                _decider.SetHelpArmed(armed, nearMissChord, secondChord);
                if (armed)
                {
                    // "H for the list, Escape to cancel" is a bare waiting
                    // state too: nothing on screen, the layer still live.
                    _layer.Touch(Environment.TickCount64);
                    StartWatchLocked();
                }
            }
        }

        /// <summary>
        /// Is the hook in a bare waiting state — after its own JJ key, or
        /// relayed as help-armed? For the window-free test that an IN-WINDOW
        /// near miss is deliberately never relayed (#693 repair round; see
        /// <c>KeyCommands.ApplicationDeactivated</c>).
        /// </summary>
        internal static bool HookIsWaiting
        {
            get { lock (_gate) return _decider.Waiting; }
        }

        // ── the bridge to a layer window (#749) ──────────────────────────

        /// <summary>
        /// The bridge's clock: every time the bridge is given, and the layer
        /// window's own ten seconds. It counts sleep, which
        /// <see cref="Environment.TickCount64"/> does not on .NET 11, so a
        /// laptop that slept in the middle does not wake with a bridge still
        /// holding keys. The bare Control gestures and the waiting JJ key stay
        /// on the other clock (see <see cref="WatchClockMs"/>). Replaced by tests.
        /// </summary>
        internal static Func<long> BridgeClockMs { get; set; } = SleepInclusiveClock.NowMs;

        /// <summary>
        /// From now on, hold the keys that follow a layer's door key pressed in
        /// another program, for the layer window to take. Until this is called
        /// the hook holds nothing: held keys that no window takes are lost.
        /// </summary>
        internal static void HoldKeysForLayerWindow()
        {
            var doors = LayerDoors.Chords();
            lock (_gate) _decider.LayerDoors = doors;
        }

        /// <summary>
        /// When the hook can no longer swallow a held Space, the window
        /// can consult the same press owner on each Space edge. Never
        /// intercept the release of a real push-to-talk hold here. It does not
        /// ask whether the hook is gone: Windows can remove it without a word.
        /// </summary>
        internal static bool RetainedSpaceAfterHookLoss(bool down)
        {
            lock (_gate)
                return _decider.RetainedSpaceAfterHookLoss(down, BridgeClockMs());
        }

        /// <summary>
        /// Called on the dispatcher with the complete hook decision. An old
        /// callback cannot open a cancelled or superseded window.
        /// </summary>
        private static void DispatchLeaderKey(SystemWideDecision decision)
        {
            if (decision.Request is { } request)
            {
                lock (_gate)
                    if (request != _decider.PendingRequest) return;
            }
            LeaderKey?.Invoke(decision.Key, decision.FromOutside, decision.Request);
        }

        /// <summary>
        /// Is the operator still waiting for this one? Not once its half second
        /// is over: they may be typing in the other program again, and a window
        /// that came forward now would take the keyboard out of their hands.
        /// </summary>
        internal static bool StillWaitedFor(SystemWideLayerRequest request)
        {
            lock (_gate) return request == _decider.PendingRequest && _decider.HoldingAt(BridgeClockMs());
        }

        /// <summary>
        /// The layer window has the keyboard. The held keys, in order, and the
        /// end of the holding, in one step under the lock, so no key falls
        /// between the two. Null when half a second had already passed, or the
        /// hook has gone: the keys are dropped and the layer has failed to open.
        /// </summary>
        internal static IReadOnlyList<SystemWideHeldKey>? TakeHeldKeys(SystemWideLayerRequest request)
        {
            IReadOnlyList<SystemWideHeldKey>? keys;
            lock (_gate) keys = _decider.TakeHeldKeys(request, BridgeClockMs());
            Tracing.TraceLineDeferred("SystemWideKeys: " + (keys == null
                ? "the layer request expired or is no longer current"
                : keys.Count + " held keys handed to the layer window"), TraceLevel.Info);
            return keys;
        }

        /// <summary>
        /// No layer will have these keys: drop them, and hold no more. A newer
        /// request is left alone.
        /// </summary>
        internal static void DropHeldKeys(SystemWideLayerRequest request)
        {
            lock (_gate)
                if (!_decider.DropHeldKeys(request)) return;
            Tracing.TraceLineDeferred("SystemWideKeys: the held keys are dropped, no layer window took them", TraceLevel.Info);
        }

        /// <summary>
        /// The layer window has lost the keyboard, or is about to give it back:
        /// see the bridge.
        /// </summary>
        /// <param name="keysDownAreItsOwn">The keys down now were pressed in the window, not in the program in front.</param>
        internal static void LayerWindowLostTheKeyboard(SystemWideLayerRequest request, bool keysDownAreItsOwn)
        {
            lock (_gate)
                _decider.LayerWindowLostTheKeyboard(request, keysDownAreItsOwn ? KeysDownNow() : Array.Empty<uint>(), BridgeClockMs());
        }

        /// <summary>The keys Windows says are down now, as virtual-key codes. Replaced by tests.</summary>
        internal static Func<IReadOnlyList<uint>> KeysDownNow { get; set; } = static () =>
        {
            var down = new List<uint>();
            for (int vk = 0x08; vk < 0xFF; vk++)   // below that are the mouse buttons
                if (PhysicalKeyState.IsDown(vk)) down.Add((uint)vk);
            // Leaving by Alt+Tab: a held Tab goes on through the open windows.
            if (PhysicalKeyState.IsDown(VK_MENU)) down.Remove((uint)WinFormsKeys.Tab);
            return down;
        };

        /// <summary>The window in front, as the bridge records it to go back to. Replaced by tests.</summary>
        internal static Func<IntPtr> ForegroundNow { get; set; } = GetForegroundWindow;

        /// <summary>Which Shift is down, as the hook sees it, before the event reaches any window.</summary>
        private static ShiftSide ShiftSideAtTheHook()
        {
            bool left = (GetAsyncKeyState(VK_LSHIFT) & 0x8000) != 0;
            bool right = (GetAsyncKeyState(VK_RSHIFT) & 0x8000) != 0;
            return left && right ? ShiftSide.Both
                : left ? ShiftSide.Left
                : right ? ShiftSide.Right
                : ShiftSide.None;
        }

        // ── the hook thread ──────────────────────────────────────────────

        /// <summary>Runs ONLY on the hook thread.</summary>
        private static void InstallOnHookThread()
        {
            if (_hookHandle != IntPtr.Zero)
                return;

            // Deferred lines only: this is the hook thread, which must get back
            // to its message loop rather than wait on the trace listener.
            try
            {
                _hookProc = HookCallback;
                using var process = Process.GetCurrentProcess();
                using var module = process.MainModule;
                _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc,
                    GetModuleHandle(module?.ModuleName), 0);

                if (_hookHandle == IntPtr.Zero)
                {
                    Tracing.TraceLineDeferred(
                        $"SystemWideKeys: SetWindowsHookEx failed, error {Marshal.GetLastWin32Error()} — " +
                        "the JJ key, push to talk and transmit lock will work only inside the window.",
                        TraceLevel.Error);
                    _hookProc = null;
                }
                else
                {
                    _everInstalled = true;
                    Tracing.TraceLineDeferred("SystemWideKeys: hook installed on the dedicated hook thread", TraceLevel.Info);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred($"SystemWideKeys.Install: {ex.Message}", TraceLevel.Error);
                _hookProc = null;
            }
        }

        /// <summary>
        /// Teardown, on the hook thread, at shutdown and process exit. A hold
        /// in flight is released on the way out: the hook that saw the down
        /// is going away, so nothing else would ever see the up.
        /// </summary>
        /// <remarks>
        /// <b>The release is posted AND the hold is handed to the watchdog
        /// AND the carrier is dropped directly (#698).</b> Until 2026-10-14
        /// this path posted the release and then reset and stopped the
        /// watch, so a hold in flight at teardown had no backstop until the
        /// UI thread processed the post — and at process exit the UI
        /// dispatcher is shutting down, so the post is simply lost. Now the
        /// watch keeps the release in flight (its not-honoured verdict kills
        /// from the pool thread if the controller is still holding after the
        /// grace), and the carrier is also dropped here, without waiting,
        /// AFTER the hook is out so that nothing on this thread can stall a
        /// keystroke. The three are redundant on purpose: a redundant unkey
        /// costs nothing.
        /// </remarks>
        private static void UnhookOnHookThread()
        {
            bool releasePtt;
            lock (_gate)
            {
                releasePtt = _decider.PttHeld;
                _decider.Reset();
                _bareGestures.Reset();
                if (releasePtt)
                {
                    _watch.HandOffHold(WatchClockMs());
                    StartWatchLocked();
                }
                else if (!_watch.Busy)
                {
                    StopWatchLocked();   // nothing in flight: the poll can rest
                }
                // A release already in flight (a fault handed it off a moment
                // ago) keeps the watch running until it is honoured or killed.
            }
            if (releasePtt) Post(() => PttEdge?.Invoke(false));

            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
                _hookProc = null;
            }

            if (releasePtt) DropCarrierWithoutWaiting("system-wide push to talk teardown with a hold in flight");
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || _faulted)
                return CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            try
            {
                long msg = (long)wParam;
                bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;
                if (!isDown && !isUp)
                    return CallNextHookEx(_hookHandle, nCode, wParam, lParam);

                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                // Seen, before anything can swallow it: the stamp first, then
                // the flag, so a reader that sees the flag sees a stamp.
                System.Threading.Volatile.Write(ref _lastKeyTime, unchecked((int)data.time));
                _everSawAKey = true;
                if (isDown && BareControlGestures.IsControlVirtualKey(data.vkCode))
                {
                    System.Threading.Volatile.Write(ref _lastControlDownTime, unchecked((int)data.time));
                    _everSawControlDown = true;
                }
                // Live modifier state from Windows, read only to recognise a
                // DOWN. Injected input counts (JAWS re-injects), as it does
                // for CwCtrlInterrupt: filtering it would exempt our audience.
                var held = new SystemWideModifiers(
                    (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0,
                    (GetAsyncKeyState(VK_MENU) & 0x8000) != 0,
                    (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0);

                SystemWideDecision d;
                uint secondKeyPid;
                BareControlRelease? bare;
                long now = Environment.TickCount64;
                long bridgeNow = BridgeClockMs();
                lock (_gate)
                {
                    // One foreground for the bridge, queued action and trace.
                    // Bare Control observes its own edge after the decision.
                    IntPtr under = isDown && _decider.Waiting ? ForegroundNow() : IntPtr.Zero;
                    secondKeyPid = ProcessOf(under);
                    // A key already down in Windows' eyes, before this event
                    // counts, was pressed in the other program.
                    bool holding = isDown && _decider.HoldingAt(bridgeNow);
                    _decider.NoteMoment(bridgeNow, secondKeyPid != (uint)_ownPid,
                        holding ? ShiftSideAtTheHook() : ShiftSide.None, under,
                        madeUp: (data.flags & LLKHF_INJECTED) != 0,
                        alreadyDown: holding && (GetAsyncKeyState((int)data.vkCode) & 0x8000) != 0);

                    d = _decider.Decide(data.vkCode, isDown, held);
                    // Every edge, passed or swallowed, in the order it came: the
                    // one place a bare Control can be told from a chord whose
                    // letter this hook eats (#835, Codex round 2, B1).
                    bare = _bareGestures.Observe(data.vkCode, isDown, now, (long)GetForegroundWindow());
                    switch (d.Action)
                    {
                        case SystemWideAction.PttDown:
                            _watch.NoteDown(WatchClockMs());
                            StartWatchLocked();
                            break;
                        case SystemWideAction.PttUp:
                            _watch.NoteUp(WatchClockMs());
                            StartWatchLocked();   // stays up until the release is seen honoured
                            break;
                    }

                    // Every key press restarts the layer's clock — the arming
                    // press itself, a modifier on its way to the second key,
                    // the JJ key's own repeats. Checked AFTER Decide, so the
                    // second key, which ends the waiting state, does not
                    // restart a clock there is nothing left to time.
                    if (isDown && _decider.Waiting)
                    {
                        _layer.Touch(now);
                        StartWatchLocked();
                    }
                }

                if (d.HelpLetGo) Post(() => LeaderHelpLetGo?.Invoke());

                // Every trace line in this callback is DEFERRED (#1438): queued
                // with the hook's own time and written by another thread. A
                // direct TraceLine takes the trace listener's lock and the
                // disk, and a stall here past Windows' low-level hook timeout
                // (at most 1000 ms) silently removes the hook. The foreground
                // program is captured as a process id here; its name is looked
                // up off this thread (NameTheForegroundLater).
                switch (d.Action)
                {
                    case SystemWideAction.PttDown:
                        {
                            uint pid = ForegroundProcessId();
                            Tracing.TraceLineDeferred("SystemWideKeys: push to talk DOWN from " + DescribeForeground(pid), TraceLevel.Info);
                            NameTheForegroundLater(pid);
                            Post(() => PttEdge?.Invoke(true));
                        }
                        break;
                    case SystemWideAction.PttUp:
                        Tracing.TraceLineDeferred("SystemWideKeys: push to talk UP", TraceLevel.Info);
                        Post(() => PttEdge?.Invoke(false));
                        break;
                    case SystemWideAction.LockToggle:
                        {
                            uint pid = ForegroundProcessId();
                            Tracing.TraceLineDeferred("SystemWideKeys: transmit lock toggled from " + DescribeForeground(pid), TraceLevel.Info);
                            NameTheForegroundLater(pid);
                            Post(() => ToggleLock?.Invoke());
                        }
                        break;
                    case SystemWideAction.LeaderArmed:
                        {
                            uint pid = ForegroundProcessId();
                            Tracing.TraceLineDeferred("SystemWideKeys: JJ key from " + DescribeForeground(pid), TraceLevel.Info);
                            NameTheForegroundLater(pid);
                            Post(() => LeaderArmed?.Invoke());
                        }
                        break;
                    case SystemWideAction.LeaderCancelled:
                        Post(() => LeaderCancelled?.Invoke());
                        break;
                    case SystemWideAction.LayerCalledOff:
                        // For a check that keys on the UI thread: a post cannot
                        // reach it, and Windows never saw this Escape.
                        TransmitKillSwitch.EscapeKeptFromWindows();
                        Tracing.TraceLineDeferred("SystemWideKeys: Escape before the layer had its window; it is called off", TraceLevel.Info);
                        // Posted like the push to talk edges, so it stops what
                        // was keyed before it and nothing keyed after it.
                        Post(() => DialogTransmitKeys.EscapeStopsTransmitting());
                        Post(() => LayerCalledOff?.Invoke(d.Request!));
                        break;
                    case SystemWideAction.LeaderKey:
                        {
                            Tracing.TraceLineDeferred("SystemWideKeys: second key " + d.Key
                                + (d.FromOutside ? " from " + DescribeForeground(secondKeyPid) : " with our own window focused"), TraceLevel.Info);
                            if (d.FromOutside) NameTheForegroundLater(secondKeyPid);
                            Post(() => DispatchLeaderKey(d));
                        }
                        break;
                }

                if (bare != null && BareControlReleased != null)
                {
                    var verdict = bare.Value;
                    Post(() => BareControlReleased?.Invoke(verdict));
                }

                if (d.Swallow)
                    return (IntPtr)1;
            }
            catch (Exception ex)
            {
                Fault(ex);
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        /// <summary>
        /// An exception in the callback. The machine is released first — every
        /// later key passes straight through — a hold in flight is unkeyed,
        /// and the hook thread is asked to unhook once this callback has
        /// returned. Nothing here waits.
        /// </summary>
        /// <remarks>
        /// <b>A hold in flight is handed to the watchdog, not just posted
        /// (#698).</b> This runs INSIDE the hook callback, so it may not
        /// block, and <see cref="PttSafetyController.KillTransmitNow"/> can —
        /// it confirms the carrier down through a sleep loop whenever a
        /// transmit check is armed. So the release is posted, the carrier is
        /// dropped without waiting, and the watch is told the hold is now a
        /// posted release: if the UI thread does not honour it within the
        /// grace, the existing not-honoured verdict runs the full kill from
        /// the pool thread, off this one. Before this the unhook that follows
        /// reset the watch, which switched the backstop off at the moment it
        /// was built for.
        /// </remarks>
        private static void Fault(Exception ex)
        {
            _faulted = true;
            bool releasePtt;
            lock (_gate)
            {
                releasePtt = _decider.PttHeld;
                _decider.Reset();
                _bareGestures.Reset();
                if (releasePtt)
                {
                    _watch.HandOffHold(WatchClockMs());
                    StartWatchLocked();
                }
            }
            // Deferred: this runs inside the hook callback (#1438).
            Tracing.TraceLineDeferred("SystemWideKeys: exception in the hook callback; passing every key through from now on and unhooking. "
                + ex, TraceLevel.Error);
            if (releasePtt)
            {
                Post(() => PttEdge?.Invoke(false));
                DropCarrierWithoutWaiting("system-wide push to talk hook fault with a hold in flight");
            }
            try
            {
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(UnhookOnHookThread));
            }
            catch (Exception post)
            {
                Tracing.TraceLineDeferred("SystemWideKeys: could not post the unhook: " + post.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// Both carriers off, now, through the controller's non-blocking
        /// drop. Never the full kill from here: see <see cref="Fault"/>.
        /// Swallows everything — a fault path that throws is no path.
        /// </summary>
        private static void DropCarrierWithoutWaiting(string source)
        {
            try
            {
                PttControllerSource?.Invoke()?.DropCarrierNow(source);
            }
            catch (Exception ex)
            {
                // Deferred: reached from Fault, inside the hook callback (#1438).
                Tracing.TraceLineDeferred("SystemWideKeys: the direct carrier drop failed: " + ex.Message, TraceLevel.Error);
            }
        }

        // ── the fail-safe poll (thread pool) ─────────────────────────────

        private static void StartWatchLocked()
        {
            if (_watchRunning) return;
            _watchRunning = true;
            if (_watchTimer == null)
                _watchTimer = new System.Threading.Timer(WatchTick, null,
                    SystemWidePttWatch.PollMs, SystemWidePttWatch.PollMs);
            else
                _watchTimer.Change(SystemWidePttWatch.PollMs, SystemWidePttWatch.PollMs);
        }

        private static void StopWatchLocked()
        {
            _watchRunning = false;
            _watchTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        }

        private static void WatchTick(object? _)
        {
            // Every line here is deferred, stamped when queued: two of this
            // poll's verdicts drop the carrier, and a stalled trace listener
            // or disk must never stand between the verdict and the carrier-off.
            try
            {
                PttSafetyController? controller = null;
                try { controller = PttControllerSource?.Invoke(); } catch { }
                bool holding = controller != null
                               && controller.State == PttSafetyController.PttState.PttHold;

                var set = _current;
                bool physicallyDown = set.PushToTalk != WinFormsKeys.None
                    && PhysicalKeyState.IsDown((int)SystemWideChord.VirtualKeyOf(set.PushToTalk));
                bool surfaceOpen = KeyHelpSurfaces.IsOpen;   // a volatile read, no marshal

                SystemWidePttWatch.Verdict verdict;
                bool stop;
                bool layerExpired;
                lock (_gate)
                {
                    long now = Environment.TickCount64;   // the layer's clock; the watch has its own
                    verdict = _watch.Poll(WatchClockMs(), physicallyDown, holding);
                    if (verdict == SystemWidePttWatch.Verdict.UnkeyMissedRelease)
                        _decider.ForceReleasePtt();

                    layerExpired = _layer.Poll(now, _decider.Waiting, surfaceOpen);
                    if (layerExpired) _decider.ExpireWaiting();

                    stop = !_watch.Busy && !_decider.Waiting;
                    if (stop) StopWatchLocked();
                }

                if (layerExpired)
                {
                    // Silent on purpose; see the class remarks. The in-window
                    // help-armed mirror is cleared the same way a let-go
                    // clears it, so it cannot linger and claim a key later.
                    Tracing.TraceLineDeferred("SystemWideKeys: the JJ key layer waited "
                        + SystemWideLayerTimeout.TimeoutMs / 1000 + " s for a second key with nothing on screen; "
                        + "closing it quietly so the next key goes to the program that has the keyboard.",
                        TraceLevel.Info);
                    Post(() => LeaderHelpLetGo?.Invoke());
                }

                switch (verdict)
                {
                    // SILENT ON PURPOSE (ruled by Noel 2026-10-07): a missed
                    // key-up is handled by posting the release ourselves, the
                    // operator has already let go, and the release goes down
                    // the same road as any other. Nothing happened that they
                    // need to hear about; the trace line is the record.
                    case SystemWidePttWatch.Verdict.UnkeyMissedRelease:
                        Tracing.TraceLineDeferred("SystemWideKeys: the push to talk key has read physically UP for "
                            + SystemWidePttWatch.MissedReleaseMs + " ms with no release seen by the hook — "
                            + "posting the release ourselves (a missed key-up fails to unkeyed).",
                            TraceLevel.Warning);
                        Post(() => PttEdge?.Invoke(false));
                        break;

                    case SystemWidePttWatch.Verdict.KillReleaseNotHonoured:
                        Tracing.TraceLineDeferred("SystemWideKeys: a push to talk release was posted "
                            + SystemWidePttWatch.ReleaseGraceMs + " ms ago and the controller still reports a held transmit — "
                            + "the UI thread is not processing it. Dropping the carrier from the watch thread.",
                            TraceLevel.Error);
                        // Noel's sentence, verbatim (ruled 2026-10-07): the
                        // release WAS seen; the transmitter kept sending.
                        // Looked up by the kill once both offs are asked.
                        controller?.KillTransmitNow("system-wide push to talk watchdog (release not honoured)",
                            () => Lexicon.Get("audio.ptt.systemwide_release_not_honoured"),
                            Radios.Speech.SpeechSubject.SystemWidePttWatchdog);
                        break;

                    // KEPT (Noel, 2026-11-08). It was ruled on 2026-10-07 as
                    // duplicating the controller's own transmit timeout and
                    // hard kill, and that premise was wrong: both start only
                    // when the controller enters Locked (StartWarningTimer and
                    // StartHardKillTimer, from EnterLocked), and a HELD push to
                    // talk is never Locked. So a held key has neither, and this
                    // backstop is the ONLY ceiling on a system-wide key held
                    // from another program, with the window healthy or frozen
                    // (#402). (Found by the 2026-11-08 second check; a held key
                    // having no time limit at all is #1020.) SINCE #1020 the
                    // controller ends every held key itself at fifteen minutes
                    // from its first press, so this is the backstop for a
                    // window that cannot: the watch reaches this verdict only
                    // a grace beyond the controller's limit, and only while the
                    // controller still reports the hold, so a hold already
                    // ended is never unkeyed or announced twice. Its old sentence
                    // said the release was not seen, which is false here: the
                    // key is still down.
                    case SystemWidePttWatch.Verdict.KillHoldTooLong:
                        Tracing.TraceLineDeferred("SystemWideKeys: push to talk has been held for "
                            + SystemWidePttWatch.MaxHoldMs / 1000 + " s. Dropping the carrier.", TraceLevel.Error);
                        Post(() => PttEdge?.Invoke(false));
                        // Looked up by the kill once both offs are asked.
                        controller?.KillTransmitNow("system-wide push to talk watchdog (hold too long)",
                            () => Lexicon.Get("audio.ptt.systemwide_held_too_long"),
                            Radios.Speech.SpeechSubject.SystemWidePttWatchdog);
                        break;
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("SystemWideKeys: watch tick failed: " + ex.Message, TraceLevel.Error);
            }
        }

        // ── helpers ──────────────────────────────────────────────────────

        /// <summary>Hand work to the UI dispatcher and return at once. Never Invoke.</summary>
        private static void Post(Action action)
        {
            var ui = _ui;
            if (ui == null) return;
            try
            {
                ui.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    try { action(); }
                    catch (Exception ex)
                    {
                        Tracing.TraceLine("SystemWideKeys: posted action failed: " + ex.Message, TraceLevel.Error);
                    }
                }));
            }
            catch (Exception ex)
            {
                // Deferred: Post is called from inside the hook callback (#1438).
                Tracing.TraceLineDeferred("SystemWideKeys: could not post to the UI dispatcher: " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// The foreground window's process id, or 0 for none. Two user32
        /// reads, neither of which sends a message, so it is safe inside the
        /// hook callback. Never throws.
        /// </summary>
        private static uint ForegroundProcessId()
        {
            try
            {
                return ProcessOf(GetForegroundWindow());
            }
            catch { return 0; }
        }

        private static uint ProcessOf(IntPtr window)
        {
            if (window == IntPtr.Zero) return 0;
            GetWindowThreadProcessId(window, out uint pid);
            return pid;
        }

        /// <summary>
        /// The foreground program as the hook's trace line names it, from the
        /// id alone: no process lookup on the hook thread (#1438).
        /// </summary>
        private static string DescribeForeground(uint pid) =>
            pid == 0 ? "no foreground window"
            : pid == (uint)_ownPid ? "our own window"
            : "process " + pid;

        /// <summary>
        /// The program's name for a process id the hook's line named, looked up
        /// on the thread pool and traced as its own deferred line, so it reads
        /// after the hook's line. Queuing is all that happens on the hook
        /// thread; <see cref="Process.GetProcessById(int)"/>, the heavier
        /// half, never runs there (#1438). Nothing for our own window or none.
        /// </summary>
        private static void NameTheForegroundLater(uint pid)
        {
            if (pid == 0 || pid == (uint)_ownPid) return;
            try
            {
                System.Threading.ThreadPool.UnsafeQueueUserWorkItem(_ =>
                {
                    string name;
                    try
                    {
                        using var p = Process.GetProcessById((int)pid);
                        name = p.ProcessName;
                    }
                    catch { name = "an unidentified program (it may have exited)"; }
                    Tracing.TraceLineDeferred("SystemWideKeys: process " + pid + " is " + name, TraceLevel.Info);
                }, null);
            }
            catch
            {
                // The name is a convenience; the hook's line already has the id.
            }
        }
    }
}
