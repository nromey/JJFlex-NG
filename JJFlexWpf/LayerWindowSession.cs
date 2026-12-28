using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf;

/// <summary>The layer window as <see cref="LayerWindowSession"/> uses it, so its rules are tested with no window.</summary>
internal interface ILayerWindow : ILayerSurface, DialogTransmitKeys.IHoldWindow
{
    /// <summary>The operator is closing it: Alt+F4, or its close button. It closes by itself afterwards.</summary>
    event EventHandler? ClosedByOperator;

    void ShowForKeys();

    /// <summary>Another layer was opened from inside it.</summary>
    void ShowLayer(string entrySentence);

    void Close();
}

/// <summary>What the layer window's session asks of the class that has the layers.</summary>
internal interface ILayerSessionHost
{
    /// <summary>A layer is live in the window, or the JJ key is waiting in it.</summary>
    bool InUse { get; }

    /// <summary>The window has the keyboard: give the layer the keys held back for it.</summary>
    void Replay(IReadOnlyList<SystemWideHeldKey> keys);

    /// <summary>Close the layer, keeping its changes, with its closing tone and no sentence.</summary>
    void CloseLayer();

    /// <summary>The window has gone, and the operator is back in the other program or somewhere else.</summary>
    void SessionEnded(bool gaveBack);

    /// <summary>The window never got the keyboard: drop the layer, keeping its values, and say so unless the operator called it off.</summary>
    void DidNotOpen(bool calledOff);
}

/// <summary>What the session stands on. Replaced by tests.</summary>
internal sealed class LayerWindowParts
{
    internal Func<string, ILayerWindow> NewWindow = sentence => new LayerWindow(sentence);

    /// <summary>So the first window is not the slow one.</summary>
    internal Action WarmUp = LayerWindow.WarmUp;

    internal ILayerDesktop Desktop = LayerForeground.RealDesktop;

    /// <summary>Run a tick again and again until the returned action is called.</summary>
    internal Func<TimeSpan, Action, Action> Every = static (interval, tick) =>
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = interval };
        timer.Tick += (_, _) => tick();
        timer.Start();
        return timer.Stop;
    };

    /// <summary>Run it once what is going on now has finished.</summary>
    internal Action<Action> WhenIdle = static action =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, action);
}

/// <summary>
/// One visit to a JJ key layer opened from another program (#749): the window
/// comes forward, the keys held meanwhile go to the layer, and at the end the
/// foreground goes back. The keys themselves are not this class's business:
/// they reach the layer as they do in any window of ours.
/// </summary>
/// <remarks>
/// <para>
/// <b>One rule for staying:</b> the window stays while a layer is live in it,
/// while the JJ key waits in it, or while a window opened from it is still open
/// (the key list, the explorer, the frequency box). Otherwise it closes.
/// </para>
/// <para>
/// <b>And two ways it is over anyway.</b> Ten seconds without a key
/// (<see cref="SystemWideLayerTimeout"/>, held while such a window is open), and
/// the keyboard going anywhere else. Both keep the layer's changes. Nothing is
/// handed back when the operator has already gone somewhere.
/// </para>
/// </remarks>
internal sealed class LayerWindowSession
{
    private static readonly TimeSpan OpeningPoll = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan OpenPoll = TimeSpan.FromMilliseconds(200);

    private readonly LayerWindowParts _parts;
    private readonly LayerForeground _foreground;
    private readonly SystemWideLayerRequest _request;
    private readonly ILayerSessionHost _host;
    private readonly SystemWideLayerTimeout _timeout = new();
    private Action _stopPolling = static () => { };
    private bool _ready, _over;

    internal LayerWindowSession(LayerWindowParts parts, SystemWideLayerRequest request, ILayerSessionHost host, string entrySentence)
    {
        _parts = parts;
        _foreground = new LayerForeground(parts.Desktop);
        _request = request;
        _host = host;
        Window = parts.NewWindow(entrySentence);
    }

    internal ILayerWindow Window { get; }

    /// <summary>The window has the keyboard and the layer has had its keys.</summary>
    internal bool Ready => _ready && !_over;

    /// <summary>How often the keyboard has left the window, for its own lists too.</summary>
    internal int KeyboardLosses { get; private set; }

    /// <summary>
    /// Show the window and bring it forward. The layer must already be stamped
    /// with it, or the keyboard landing here closes the layer (#846).
    /// </summary>
    internal void Open()
    {
        // Asked before the window is shown: showing it may already touch the
        // other program's input.
        if (_foreground.ProgramInFrontIsHung(Window))
        {
            Fail("the program in front has stopped answering");
            return;
        }
        if (NoLongerWaitedFor()) return;
        Window.Deactivated += (_, _) => LostTheKeyboard();
        Window.ClosedByOperator += (_, _) => End("closed by the operator", closeWindow: false);
        try
        {
            Window.ShowForKeys();
            // Showing it can take a while, and coming forward now could take
            // the keyboard out of the operator's hands.
            if (NoLongerWaitedFor()) return;
            if (_foreground.Forward(Window, StillWanted) == LayerForward.ProgramHung)
            {
                Fail("the program in front has stopped answering");
                return;
            }
        }
        catch (Exception ex)
        {
            Fail("it could not be shown: " + ex.Message);
            return;
        }
        if (_foreground.HasKeyboard(Window)) TakeTheKeys();
        else if (!NoLongerWaitedFor()) _stopPolling = _parts.Every(OpeningPoll, PollOpening);
    }

    private bool StillWanted() => SystemWideKeys.StillWaitedFor(_request);

    private bool NoLongerWaitedFor()
    {
        if (StillWanted()) return false;
        Fail("nobody was waiting for it any more");
        return true;
    }

    /// <summary>Escape, at the hook, while this window was on its way.</summary>
    internal void CallOff(SystemWideLayerRequest request)
    {
        if (ReferenceEquals(request, _request)) Fail("Escape called it off");
    }

    private void PollOpening()
    {
        if (_ready || _over) return;
        if (_foreground.HasKeyboard(Window))
        {
            TakeTheKeys();
            return;
        }
        _foreground.FocusIfInFront(Window, StillWanted);
        NoLongerWaitedFor();   // which closes it
    }

    private void TakeTheKeys()
    {
        _stopPolling();
        var keys = SystemWideKeys.TakeHeldKeys(_request);
        if (keys == null)
        {
            Fail("it had the keyboard too late");
            return;
        }
        _ready = true;
        _timeout.Touch(SystemWideKeys.BridgeClockMs());
        _stopPolling = _parts.Every(OpenPoll, Poll);
        try { _host.Replay(keys); }
        catch
        {
            KeyFailed();
            throw;
        }
        if (!_host.InUse) Settle();
    }

    /// <summary>A key pressed in the window has been dealt with. True when that was the end of it.</summary>
    /// <param name="closedALayer">The key closed a layer: the answer is known now.</param>
    internal bool AfterKey(bool closedALayer)
    {
        if (!Ready) return _over;
        _timeout.Touch(SystemWideKeys.BridgeClockMs());
        if (_host.InUse) return false;
        // Not at once after a key that closed no layer: the JJ key's own list
        // opens the explorer only when it has closed and all is quiet, and that
        // comes first in the same queue.
        if (closedALayer) Settle();
        else _parts.WhenIdle(Settle);
        return _over;
    }

    /// <summary>The five-times-a-second look.</summary>
    internal void Poll()
    {
        if (!Ready) return;
        bool openFromHere = _parts.Desktop.OwnsOpenWindow(Window.Handle);
        if (_timeout.Poll(SystemWideKeys.BridgeClockMs(), waiting: true, surfaceOpen: openFromHere))
            End("ten seconds without a key");
        else
            Settle();
    }

    private void LostTheKeyboard()
    {
        if (!Ready) return;
        KeyboardLosses++;
        // A key still down goes on in whatever has the keyboard now.
        SystemWideKeys.LayerWindowLostTheKeyboard(_request, keysDownAreItsOwn: true);
        _parts.WhenIdle(Settle);
    }

    private void Settle()
    {
        if (!Ready || _parts.Desktop.OwnsOpenWindow(Window.Handle)) return;
        IntPtr front = _parts.Desktop.ForegroundWindow;
        if (front != IntPtr.Zero && front != Window.Handle) End("the keyboard went elsewhere");
        else if (!_host.InUse) End("nothing is open in it");
    }

    /// <summary>A key in the window threw: the visit is over, and what it threw is the caller's to pass on.</summary>
    internal void KeyFailed() => End("a key in it failed");

    /// <summary>Alt+F4 was among the keys held back: Windows never saw it, so it closes nothing by itself.</summary>
    internal void CloseForOperator() => End("closed by the operator");

    /// <summary>Another door was opened from outside before this one was finished with.</summary>
    internal void Supersede() => End("another layer was asked for");

    private void End(string why, bool closeWindow = true)
    {
        if (_over) return;
        _over = true;
        bool gaveBack = LeaveTheWindow(() => { if (_host.InUse) _host.CloseLayer(); }, closeWindow);
        Tracing.TraceLine("LayerWindow: over, " + why + (gaveBack ? "; the foreground is back where it was" : "; nothing handed back"),
            TraceLevel.Info);
        _host.SessionEnded(gaveBack);
    }

    private void Fail(string why)
    {
        if (_over) return;
        _over = true;
        LeaveTheWindow(static () => { }, closeWindow: true);
        Tracing.TraceLine("LayerWindow: the layer did not open, " + why, TraceLevel.Warning);
        _host.DidNotOpen(_request.CalledOff);
    }

    /// <summary>
    /// What every ending does. Each step runs whatever became of the one
    /// before: a window left up would keep the keyboard with nothing behind it.
    /// </summary>
    /// <returns>True when the foreground went back.</returns>
    private bool LeaveTheWindow(Action closeLayer, bool closeWindow)
    {
        bool gaveBack = false;
        Step(_stopPolling);
        Step(() => SystemWideKeys.DropHeldKeys(_request));
        Step(closeLayer);
        // Before the foreground goes back, so no repeat of a key still down
        // reaches the other program. With something else in front already, the
        // keys down now are that program's.
        Step(() => SystemWideKeys.LayerWindowLostTheKeyboard(_request,
            keysDownAreItsOwn: _parts.Desktop.ForegroundWindow == Window.Handle));
        // Before the window closes: see LayerForeground.Back. It does nothing
        // when the operator is no longer here.
        Step(() => gaveBack = _foreground.Back(Window, _request.ReturnWindow));
        if (closeWindow) Step(Window.Close);
        return gaveBack;

        static void Step(Action step)
        {
            try { step(); }
            catch (Exception ex) { Tracing.TraceLine("LayerWindow: a step of closing it failed: " + ex, TraceLevel.Error); }
        }
    }
}
