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
    /// <para>The hook is installed through a function the caller supplies, so
    /// the decision (armed, which window, once) is tested without one.</para>
    /// </remarks>
    public sealed class ForegroundReturnWatch : IDisposable
    {
        private readonly Func<Action<IntPtr>, IDisposable?> _install;
        private readonly Func<IntPtr, bool> _isShell;
        private readonly Action _retry;
        private IDisposable? _hook;

        /// <param name="install">Installs a foreground-change listener and returns what removes it; null when it could not.</param>
        /// <param name="isShell">True when the window now in front is the shell's own.</param>
        /// <param name="retry">The shell's guarded landing, tried again.</param>
        public ForegroundReturnWatch(Func<Action<IntPtr>, IDisposable?> install, Func<IntPtr, bool> isShell, Action retry)
        {
            _install = install ?? throw new ArgumentNullException(nameof(install));
            _isShell = isShell ?? throw new ArgumentNullException(nameof(isShell));
            _retry = retry ?? throw new ArgumentNullException(nameof(retry));
        }

        /// <summary>True while it is listening.</summary>
        public bool Armed => _hook != null;

        /// <summary>Start listening, if not already. Call while the sentence is owed.</summary>
        public void Arm()
        {
            if (_hook != null) return;
            try { _hook = _install(ForegroundChanged); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: could not listen for the foreground: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
            if (_hook != null)
                Tracing.TraceLine("ForegroundReturnWatch: listening for Home's window to come back to the front", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>Stop listening. Call once nothing is owed.</summary>
        public void Disarm()
        {
            var hook = _hook;
            _hook = null;
            if (hook == null) return;
            try { hook.Dispose(); }
            catch (Exception ex) { Tracing.TraceLine("ForegroundReturnWatch: removing the listener threw: " + ex.Message, System.Diagnostics.TraceLevel.Warning); }
        }

        /// <summary>The foreground window changed to <paramref name="window"/>.</summary>
        public void ForegroundChanged(IntPtr window)
        {
            if (_hook == null || window == IntPtr.Zero || !_isShell(window)) return;
            _retry();
        }

        /// <inheritdoc/>
        public void Dispose() => Disarm();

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

            [DllImport("user32.dll")]
            private static extern bool UnhookWinEvent(IntPtr hook);

            // Held in a field: the native side keeps only a function pointer,
            // and a collected delegate would crash the next callback.
            private readonly WinEventProc _proc;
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
                if (handle != IntPtr.Zero) UnhookWinEvent(handle);
            }
        }
    }
}
