using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace JJFlexWpf;

/// <summary>
/// The small window that holds the keyboard for a JJ key layer opened from
/// another program (#749; "a little layer window", Noel, 2026-12-16).
/// </summary>
/// <remarks>
/// <para>
/// <b>What the screen reader says is the announcement.</b> The title names the
/// program and the one focusable element carries the layer's own entry
/// sentence, so landing here reads both. Our own entry speech was cut off by
/// the reader within 24 ms every time on 2026-10-17; what the reader says
/// about a focus change does not have that race.
/// </para>
/// <para>
/// <b>Not a <see cref="JJFlexDialog"/>, on purpose.</b> That makes the main
/// window its owner, which would drag the main window out over the program the
/// operator is in; it closes on Escape by itself, where Escape here belongs to
/// the layer; it says its own title; and its watchdog takes the foreground
/// back.
/// </para>
/// </remarks>
internal sealed class LayerWindow : Window, ILayerWindow
{
    private static bool _warm;
    private static nint _onScreen;
    private bool _shown, _closing;

    private readonly TextBlock _sentence;

    internal LayerWindow(string entrySentence)
    {
        Title = Radios.Lexicon.Get("leader.systemwide.window_title");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;   // it comes forward in a step of its own, if it is still wanted by then
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _sentence = new TextBlock { Focusable = true, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
        Content = _sentence;
        FocusManager.SetFocusedElement(this, _sentence);
        ShowLayer(entrySentence);
    }

    /// <summary>The layer this window is for now, by its own entry sentence.</summary>
    public void ShowLayer(string entrySentence)
    {
        _sentence.Text = entrySentence;
        AutomationProperties.SetName(_sentence, entrySentence);
    }

    /// <summary>
    /// Show it, able to receive keys: the main loop is WinForms, which passes
    /// no key to a WPF window shown beside it without the interop call.
    /// </summary>
    public void ShowForKeys()
    {
        _shown = true;
        System.Threading.Volatile.Write(ref _onScreen, new WindowInteropHelper(this).EnsureHandle());
        Show();
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
    }

    /// <summary>
    /// Build one and throw it away, unseen, so the first real one is not the
    /// slow one. For the JJ key's own press from another program, while the
    /// second key is still on its way. Does nothing after the first time.
    /// </summary>
    internal static void WarmUp()
    {
        if (_warm) return;
        _warm = true;
        var window = new LayerWindow("");
        new WindowInteropHelper(window).EnsureHandle();
        window.Close();
    }

    /// <summary>
    /// The layer window on screen now, zero for none. Our dialogs' watchdog must
    /// not count it as ours, and a key list opened from it is owned by it.
    /// </summary>
    internal static nint OnScreen => System.Threading.Volatile.Read(ref _onScreen);

    /// <inheritdoc/>
    public event EventHandler? ClosedByOperator;

    void ILayerWindow.Close()
    {
        _closing = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closing) return;
        _closing = true;
        ClosedByOperator?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_shown) System.Threading.Volatile.Write(ref _onScreen, 0);
        base.OnClosed(e);
    }

    /// <summary>A check runs in its own window, never in this one.</summary>
    bool DialogTransmitKeys.IHoldWindow.HandlesAudioCheckEscape => false;

    IntPtr ILayerSurface.Handle => new WindowInteropHelper(this).Handle;

    void ILayerSurface.TakeFocus()
    {
        Activate();
        _sentence.Focus();
    }

    bool ILayerSurface.ElementHasFocus => _sentence.IsKeyboardFocused;
}
