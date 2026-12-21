#nullable enable
using System;
using System.Runtime.InteropServices;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// Watches for the shell's window actually getting the foreground back,
    /// while a cancelled connect's sentence is owed (#1453, repair 4). Armed
    /// only while the sentence waits; each time the foreground moves to the
    /// shell it asks the shell to try its guarded landing again.
    /// </summary>
    /// <remarks>
    /// <para><b>The harness bench at the repair 3 merge (6d284b3e4).</b> A
    /// startup cancel, then the operator switched to Notepad. The landing
    /// rightly waited, and Notepad kept the foreground throughout. But the
    /// shell's WM_ACTIVATE arrived about 1.3 s in, while Notepad was still in
    /// front: the shell became its own thread's active window in the
    /// background. When the foreground really came back (by a foreground call,
    /// a real Alt+Tab, or UI Automation focus) no WM_ACTIVATE came, because the
    /// window was already its thread's active one, and keyboard focus was
    /// already within Home, so no focus event came either. Neither trigger
    /// fires on the one event that matters, and the sentence stayed owed for
    /// good.</para>
    /// <para><b>So this listens for the foreground itself:</b> the system's
    /// EVENT_SYSTEM_FOREGROUND, which Windows raises whenever the foreground
    /// window changes, for any process and even between windows of one thread
    /// (the documented definition). It is an out-of-context hook, so the
    /// callback arrives through the installing thread's message loop: the
    /// shell's UI thread.</para>
    /// <para><b>Repair 5: the event is not enough either, so it also POLLS.</b>
    /// The bench at the repair 4 merge (6b26e2bab): the watch armed at 0.96 s,
    /// and the foreground event fired for the shell at about 1.24 s while a
    /// 5 ms poll of the foreground still showed Notepad; on the real return at
    /// about 8.7 s no foreground event came at all, and NVDA, which follows the
    /// same event, said nothing either. So while armed, the watch also samples
    /// the foreground every <see cref="PollMs"/> and retries on the EDGE where
    /// the shell's own window becomes the one in front. The timer exists only
    /// while a sentence is owed, and a sample is one GetForegroundWindow call,
    /// so it costs nothing when idle and almost nothing when not. It runs
    /// while the shell is in front too, because only a sample there can see
    /// the operator leave and so recognise the next return as a return.</para>
    /// <para><b>Repair 6 (Codex's recheck of 259907a88): its life is the
    /// sentence's.</b> It used to stop only when a landing ran, so a door, a
    /// new attempt or a settled connect that ended the sentence while the
    /// operator was away left the listener and the timer running with nothing
    /// owed, possibly for the rest of the session. It now follows the
    /// briefing (<see cref="Follow"/>): the moment the carried ending stops
    /// existing, by any route (<see cref="ConnectBriefing.CarriedEnded"/>), it
    /// stops, with no foreground change needed. On shutdown it is
    /// <see cref="Close"/>d for good, so a retry already posted cannot start
    /// it again. And its edge starts from "not in front", so a return in the
    /// gap between the landing's foreground read and the watch's first sample
    /// is seen by that first sample; a shell already in front costs one extra
    /// guarded retry, then it is quiet.</para>
    /// <para>The hook, the timer and the foreground read are supplied by the
    /// caller, so the decision (armed, which window, the edge, once) is
    /// tested without any of them.</para>
    /// </remarks>
    public sealed class ForegroundReturnWatch : IDisposable
    {
        /// <summary>How often the foreground is sampled while armed.</summary>
        public const int PollMs = 250;

        private readonly Func<Action<IntPtr>, IDisposable?> _install;
        private readonly Func<Action, IDisposable> _startPoll;
        private readonly Func<IntPtr> _readForeground;
        private readonly Func<IntPtr, bool> _isShell;
        private readonly Action _retry;
        private bool _armed;
        private IDisposable? _hook;
        private IDisposable? _poll;
        private bool _shellWasInFront;
        private bool _closed;
        private ConnectBriefing? _followed;
        private Action? _onEnded;

        /// <param name="install">Installs a foreground-change listener and returns what removes it; null when it could not.
        /// The fast path; the poll does not depend on it.</param>
        /// <param name="startPoll">Starts calling the action every <see cref="PollMs"/> on the shell's thread and returns what stops it.</param>
        /// <param name="readForeground">The window in front now (GetForegroundWindow).</param>
        /// <param name="isShell">True when the window now in front is the shell's own.</param>
        /// <param name="retry">The shell's guarded landing, tried again.</param>
        public ForegroundReturnWatch(Func<Action<IntPtr>, IDisposable?> install, Func<Action, IDisposable> startPoll,
            Func<IntPtr> readForeground, Func<IntPtr, bool> isShell, Action retry)
        {
            _install = install ?? throw new ArgumentNullException(nameof(install));
            _startPoll = startPoll ?? throw new ArgumentNullException(nameof(startPoll));
            _readForeground = readForeground ?? throw new ArgumentNullException(nameof(readForeground));
            _isShell = isShell ?? throw new ArgumentNullException(nameof(isShell));
            _retry = retry ?? throw new ArgumentNullException(nameof(retry));
        }

        /// <summary>True while it is watching.</summary>
        public bool Armed => _armed;

        /// <summary>Start watching, if not already. Call while the sentence is owed.</summary>
        public void Arm()
        {
            if (_armed || _closed) return;
            _armed = true;
            // Repair 6: the edge starts from "not in front", whatever is in
            // front now. The landing that armed this read the foreground a
            // moment ago and found it elsewhere (or waited for something else);
            // a return in between, with no event, would otherwise be taken as
            // the starting state and never seen as a return.
            _shellWasInFront = false;
            bool inFrontNow = ShellInFront(SafeRead());
            try { _hook = _install(ForegroundChanged); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: could not listen for the foreground: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
            try { _poll = _startPoll(Poll); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: could not start sampling the foreground: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
            Tracing.TraceLine(
                "ForegroundReturnWatch: listening for Home's window to come back to the front"
                + $" (event {(_hook != null ? "on" : "unavailable")}, sampling every {PollMs} ms {(_poll != null ? "on" : "unavailable")}; Home's window {(inFrontNow ? "is" : "is not")} in front now)",
                System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>Stop watching. Call once nothing is owed.</summary>
        public void Disarm()
        {
            if (!_armed) return;
            _armed = false;
            var hook = _hook;
            var poll = _poll;
            _hook = null;
            _poll = null;
            try { poll?.Dispose(); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: stopping the sampling threw: " + ex.Message, System.Diagnostics.TraceLevel.Warning); }
            try { hook?.Dispose(); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: removing the listener threw: " + ex.Message, System.Diagnostics.TraceLevel.Warning); }
        }

        /// <summary>
        /// Stop watching because the sentence it waited for is gone; traced so
        /// a trace shows why it stopped. Nothing when it was not watching.
        /// </summary>
        public void Retire(string why)
        {
            if (!_armed) return;
            Disarm();
            Tracing.TraceLine($"ForegroundReturnWatch: stopped - {why}", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// Stop the moment <paramref name="briefing"/>'s carried ending stops
        /// existing, by any route (<see cref="ConnectBriefing.CarriedEnded"/>).
        /// That event is raised on whatever thread ended it, so the stop is
        /// handed to <paramref name="onOwnerThread"/>, which runs it on the
        /// thread that installed the listener and the timer. When it runs, the
        /// watch stops only if nothing is carried then: a newer attempt's
        /// sentence carried in between keeps it.
        /// </summary>
        public void Follow(ConnectBriefing briefing, Action<Action> onOwnerThread)
        {
            if (briefing == null) throw new ArgumentNullException(nameof(briefing));
            if (onOwnerThread == null) throw new ArgumentNullException(nameof(onOwnerThread));
            Unfollow();
            if (_closed) return;
            _followed = briefing;
            _onEnded = () => onOwnerThread(() =>
            {
                if (_closed || !_armed) return;
                if (briefing.CarriedState == ConnectBriefing.CarriedEndingState.None)
                    Retire("the sentence it waited for is gone (said, dropped at a door, replaced by a new attempt, or outlived by a connect)");
            });
            briefing.CarriedEnded += _onEnded;
        }

        private void Unfollow()
        {
            var followed = _followed;
            var onEnded = _onEnded;
            _followed = null;
            _onEnded = null;
            if (followed != null && onEnded != null) followed.CarriedEnded -= onEnded;
        }

        /// <summary>True once <see cref="Close"/> has run; it never watches again.</summary>
        public bool Closed => _closed;

        /// <summary>
        /// The application is closing: stop, stop following the briefing, and
        /// refuse every later <see cref="Arm"/>, so a retry already posted to
        /// the shell's thread cannot start it again. Call on the owning thread.
        /// </summary>
        public void Close()
        {
            if (_closed) return;
            _closed = true;
            bool wasArmed = _armed;
            Disarm();
            Unfollow();
            Tracing.TraceLine($"ForegroundReturnWatch: closed for shutdown{(wasArmed ? " while a sentence was still owed" : "")}",
                System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>The fast path: Windows reported the foreground window changed to <paramref name="window"/>.</summary>
        public void ForegroundChanged(IntPtr window)
        {
            if (!_armed || window == IntPtr.Zero || !_isShell(window)) return;
            _retry();
        }

        /// <summary>
        /// One sample of the foreground: retry on the edge where Home's window
        /// comes to the front, and only then, so a shell that stays in front
        /// while the sentence waits for something else is not retried four
        /// times a second.
        /// </summary>
        public void Poll()
        {
            if (!_armed) return;
            bool now = ShellInFront(SafeRead());
            bool arrived = now && !_shellWasInFront;
            _shellWasInFront = now;
            if (!arrived) return;
            Tracing.TraceLine("ForegroundReturnWatch: Home's window is in front again (seen by sampling the foreground)", System.Diagnostics.TraceLevel.Info);
            _retry();
        }

        private bool ShellInFront(IntPtr window) => window != IntPtr.Zero && _isShell(window);

        private IntPtr SafeRead()
        {
            try { return _readForeground(); }
            catch { return IntPtr.Zero; }
        }

        /// <summary>A stop action as an <see cref="IDisposable"/>, for the poll's timer.</summary>
        public static IDisposable OnDispose(Action stop) => new Stopper(stop ?? throw new ArgumentNullException(nameof(stop)));

        private sealed class Stopper : IDisposable
        {
            private Action? _stop;
            public Stopper(Action stop) => _stop = stop;
            public void Dispose() { var s = _stop; _stop = null; s?.Invoke(); }
        }

        /// <inheritdoc/>
        public void Dispose() => Close();

        /// <summary>
        /// The real listener: EVENT_SYSTEM_FOREGROUND, out of context, every
        /// process. Must be installed on a thread with a message loop, which
        /// is where the callback arrives.
        /// </summary>
        public static IDisposable? InstallSystemForegroundHook(Action<IntPtr> onForeground)
        {
            if (onForeground == null) throw new ArgumentNullException(nameof(onForeground));
            var hook = new SystemForegroundHook(onForeground);
            return hook.Installed ? hook : null;
        }

        private sealed class SystemForegroundHook : IDisposable
        {
            private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
            private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

            private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

            [DllImport("user32.dll")]
            private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
                WinEventProc proc, uint idProcess, uint idThread, uint flags);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool UnhookWinEvent(IntPtr hook);

            // Held in a field: the native side keeps only a function pointer,
            // and a collected delegate would crash the next callback.
            private readonly WinEventProc _proc;
            private static readonly System.Collections.Generic.List<SystemForegroundHook> s_unremoved = new();
            private IntPtr _handle;

            internal SystemForegroundHook(Action<IntPtr> onForeground)
            {
                _proc = (h, e, hwnd, obj, child, thread, time) =>
                {
                    try { onForeground(hwnd); }
                    catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: the foreground callback threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
                };
                _handle = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
            }

            internal bool Installed => _handle != IntPtr.Zero;

            public void Dispose()
            {
                var handle = _handle;
                _handle = IntPtr.Zero;
                if (handle == IntPtr.Zero) return;
                if (UnhookWinEvent(handle)) return;
                int error = Marshal.GetLastWin32Error();
                // The system may still call the listener, so its delegate must
                // outlive this object: kept for the life of the process.
                lock (s_unremoved) s_unremoved.Add(this);
                Tracing.TraceLine($"ForegroundReturnWatch: UnhookWinEvent failed (error {error}); the listener is kept alive for the rest of the session, so a late callback is safe and, with the watch stopped, does nothing",
                    System.Diagnostics.TraceLevel.Error);
            }
        }
    }
}
