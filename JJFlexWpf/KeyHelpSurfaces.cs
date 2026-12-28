using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;

namespace JJFlexWpf;

/// <summary>
/// Whether a key help surface — the JJ key explorer, a layer's key list, the
/// Explain This reader — is open right now. Sprint 44 Track K (#158, #519).
/// </summary>
/// <remarks>
/// <para>
/// <b>The surface is asked first, and gives the layer everything it does not
/// need itself.</b> While a value sub-layer is live,
/// <c>KeyCommands.AnyWindowPreviewKeyDown</c> tunnels EVERY key in EVERY
/// window through the layer before the window sees it — which is what lets the
/// mic check work from inside the Audio Workshop. Here that would leave the
/// operator no way to read: a list's arrows would adjust the volume. So the
/// dispatcher stands down while a surface is open.
/// </para>
/// <para>
/// <b>A layer's key list then sends the layer's own keys on to the layer</b>
/// (<see cref="LayerKeyList"/>). Ruled by Noel 2026-12-27 10:54: "pressing l
/// to find legacy nr if it jumps to the list should jsut freaking toggle it".
/// The list keeps only the plain arrows, Home, End, the page keys, Tab, Enter,
/// Escape and Ctrl+F1. Until then this said the layer must not take any of
/// the surface's keys, and a letter jumped to a row instead of acting. The
/// explorer still keeps every key: running from it is ruled (2026-10-28) and
/// not built.
/// </para>
/// <para>
/// The one-shot leader is left alone:
/// Ctrl+J inside a help surface still arms, and its follow-on chord still
/// fires, because "the JJ key works inside dialogs" is a promise the help
/// dialogs should keep too. Escape closes the surface, not the layer — one
/// Escape per thing, and the layer is still there when the surface is gone.
/// </para>
/// <para>
/// A count, not a flag, because the list can open the explorer and both are
/// surfaces.
/// </para>
/// </remarks>
public static class KeyHelpSurfaces
{
    private static int _open;

    public static bool IsOpen => Volatile.Read(ref _open) > 0;

    // Marked at Attach, not at Loaded: a surface can take the keyboard before
    // Loaded raises and IsOpen counts it, and the value layer must not take
    // that for some other window (#846).
    private static readonly ConditionalWeakTable<Window, object> _surfaces = new();

    /// <summary>Is this window a key help surface, shown yet or not?</summary>
    public static bool IsSurface(Window window) => _surfaces.TryGetValue(window, out _);

    /// <summary>
    /// Count <paramref name="window"/> as a surface from the moment it is
    /// shown until it closes. Loaded and Closed are each honoured once per
    /// window, whatever WPF does.
    /// </summary>
    public static void Attach(Window window)
    {
        _surfaces.AddOrUpdate(window, new object());
        // Opened from the layer window (#749), it is that window's: closing it
        // then goes back there, not to the main window.
        if (LayerWindow.OnScreen is nint layer and not 0)
            new System.Windows.Interop.WindowInteropHelper(window).Owner = layer;
        bool counted = false;
        window.Loaded += (_, _) =>
        {
            if (counted) return;
            counted = true;
            Interlocked.Increment(ref _open);
        };
        window.Closed += (_, _) =>
        {
            if (!counted) return;
            counted = false;
            if (Interlocked.Decrement(ref _open) < 0) Interlocked.Exchange(ref _open, 0);
        };
    }
}
