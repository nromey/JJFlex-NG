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
internal sealed class LayerWindow : Window, ILayerSurface
{
    private static bool _warm;

    private readonly TextBlock _sentence;

    internal LayerWindow(string entrySentence)
    {
        Title = Radios.Lexicon.Get("leader.systemwide.window_title");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _sentence = new TextBlock { Focusable = true, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
        Content = _sentence;
        FocusManager.SetFocusedElement(this, _sentence);
        ShowLayer(entrySentence);
    }

    /// <summary>The layer this window is for now, by its own entry sentence.</summary>
    internal void ShowLayer(string entrySentence)
    {
        _sentence.Text = entrySentence;
        AutomationProperties.SetName(_sentence, entrySentence);
    }

    /// <summary>
    /// Show it, able to receive keys: the main loop is WinForms, which passes
    /// no key to a WPF window shown beside it without the interop call.
    /// </summary>
    internal void ShowForKeys()
    {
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

    IntPtr ILayerSurface.Handle => new WindowInteropHelper(this).Handle;

    void ILayerSurface.TakeFocus()
    {
        Activate();
        _sentence.Focus();
    }

    bool ILayerSurface.ElementHasFocus => _sentence.IsKeyboardFocused;
}
