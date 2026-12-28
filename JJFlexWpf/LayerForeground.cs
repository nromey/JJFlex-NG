using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using JJTrace;

namespace JJFlexWpf;

/// <summary>What <see cref="LayerForeground"/> needs of the layer window.</summary>
internal interface ILayerSurface
{
    IntPtr Handle { get; }

    /// <summary>WPF's half of coming forward: activate, and put the focus on the layer's one element.</summary>
    void TakeFocus();

    /// <summary>WPF's keyboard focus is on that element.</summary>
    bool ElementHasFocus { get; }
}

/// <summary>The Windows calls behind <see cref="LayerForeground"/>, so its rules can be tested with no desktop.</summary>
internal interface ILayerDesktop
{
    IntPtr ForegroundWindow { get; }

    /// <summary>The window of this thread that has the Windows focus.</summary>
    IntPtr FocusWindow { get; }

    bool IsWindow(IntPtr window);
    bool IsHung(IntPtr window);

    /// <summary>Bring a window of ours forward over whatever is there, attached to that program's input meanwhile, if it is still wanted once attached.</summary>
    void RaiseAttached(IntPtr window, Func<bool> stillWanted);

    bool SetForeground(IntPtr window);

    /// <summary>A window opened from this one, and owned by it, is on screen.</summary>
    bool OwnsOpenWindow(IntPtr window);
}

/// <summary>How an attempt to bring the layer window forward stands.</summary>
internal enum LayerForward
{
    /// <summary>It has the keyboard.</summary>
    HasKeyboard,

    /// <summary>Not yet. Ask <see cref="LayerForeground.HasKeyboard"/> again until the bridge's half second is over.</summary>
    NotYet,

    /// <summary>The program in front has stopped answering. Nothing was tried, and the layer cannot open.</summary>
    ProgramHung,
}

/// <summary>
/// Brings the layer window forward from another program, and gives the
/// foreground back (#749). Forward is the way the probe of 2026-12-27 measured
/// at 45 of 45: attached to the other program's input
/// (<see cref="Radios.WindowActivation.RaiseOver"/>). UI thread only.
/// </summary>
/// <remarks>
/// <b>A program that is hung is never attached to</b>, because attaching ties
/// this thread to its thread. Windows' own word for hung is the only gate: a
/// program that is merely busy must go ahead, and the probe showed that it
/// works. A program that hung a moment ago, which Windows does not call hung
/// yet, has not been measured.
/// </remarks>
internal sealed class LayerForeground
{
    private readonly ILayerDesktop _desktop;

    internal static ILayerDesktop RealDesktop { get; } = new WindowsDesktop();

    internal LayerForeground(ILayerDesktop? desktop = null) => _desktop = desktop ?? RealDesktop;

    /// <summary>Has the program in front, not this window, stopped answering?</summary>
    internal bool ProgramInFrontIsHung(ILayerSurface window)
    {
        IntPtr front = _desktop.ForegroundWindow;
        return front != IntPtr.Zero && front != window.Handle && _desktop.IsHung(front);
    }

    /// <summary>Windows brought it forward a moment after the attempt: WPF's half again.</summary>
    internal void FocusIfInFront(ILayerSurface window, Func<bool> stillWanted)
    {
        if (window.Handle != IntPtr.Zero && _desktop.ForegroundWindow == window.Handle && stillWanted()) window.TakeFocus();
    }

    /// <summary>One attempt, on a window that is already shown.</summary>
    /// <param name="stillWanted">Asked at each step that could take the keyboard: the one before it may have been slow.</param>
    internal LayerForward Forward(ILayerSurface window, Func<bool> stillWanted)
    {
        IntPtr front = _desktop.ForegroundWindow;
        if (front != window.Handle)
        {
            if (ProgramInFrontIsHung(window)) return LayerForward.ProgramHung;
            if (!stillWanted()) return LayerForward.NotYet;
            try
            {
                _desktop.RaiseAttached(window.Handle, stillWanted);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("LayerForeground: raising the layer window failed: " + ex.Message, TraceLevel.Warning);
            }
        }
        if (!stillWanted()) return LayerForward.NotYet;
        window.TakeFocus();
        return HasKeyboard(window) ? LayerForward.HasKeyboard : LayerForward.NotYet;
    }

    /// <summary>
    /// Does the layer window have the keyboard? Read from Windows and from
    /// WPF, never from what the raising call returned: the foreground window,
    /// the Windows focus and WPF's own focus must all be the layer's.
    /// </summary>
    internal bool HasKeyboard(ILayerSurface window) =>
        window.Handle != IntPtr.Zero
        && _desktop.ForegroundWindow == window.Handle
        && _desktop.FocusWindow == window.Handle
        && window.ElementHasFocus;

    /// <summary>
    /// Give the foreground back to the window that had it when the door key
    /// was pressed. Call it BEFORE closing the layer window: Windows allows
    /// the plain call only while the foreground is ours. Does nothing, and
    /// returns false, when the operator has already gone somewhere else or
    /// that window no longer exists.
    /// </summary>
    internal bool Back(ILayerSurface window, IntPtr previous)
    {
        if (previous == IntPtr.Zero || _desktop.ForegroundWindow != window.Handle || !_desktop.IsWindow(previous)) return false;
        return _desktop.SetForeground(previous);
    }

    private sealed class WindowsDesktop : ILayerDesktop
    {
        public IntPtr ForegroundWindow => GetForegroundWindow();
        public IntPtr FocusWindow => GetFocus();
        bool ILayerDesktop.IsWindow(IntPtr window) => IsWindow(window);
        public bool IsHung(IntPtr window) => IsHungAppWindow(window);
        public void RaiseAttached(IntPtr window, Func<bool> stillWanted) => Radios.WindowActivation.RaiseOver(window, stillWanted);
        public bool SetForeground(IntPtr window) => SetForegroundWindow(window);

        public bool OwnsOpenWindow(IntPtr window)
        {
            IntPtr popup = GetWindow(window, GW_ENABLEDPOPUP);
            return popup != IntPtr.Zero && popup != window && IsWindowVisible(popup);
        }

        private const uint GW_ENABLEDPOPUP = 6;

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetFocus();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsHungAppWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
