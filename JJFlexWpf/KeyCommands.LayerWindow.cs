using System;
using System.Collections.Generic;
using System.Linq;
using Radios;
using Radios.Speech;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf;

/// <summary>
/// A JJ key layer opened from another program (#749), this class's half: the
/// layer is the ordinary one and its keys take the ordinary road
/// (<see cref="AnyWindowPreviewKeyDown"/>). <see cref="LayerWindowSession"/>
/// has the window, when it stays and when it goes.
/// </summary>
public partial class KeyCommands
{
    /// <summary>What the layer window stands on. Replaced by tests.</summary>
    internal LayerWindowParts LayerWindowParts { get; set; } = new();

    private LayerWindowSession? _layerWindow;

    /// <summary>For the window-free tests: the session, while there is one.</summary>
    internal LayerWindowSession? LayerWindowOpen => _layerWindow;

    /// <summary>For the window-free tests: the window the live layer is stamped with.</summary>
    internal object? LiveLayerWindow => _liveLayerWindow;

    private bool _openingForAnotherProgram;
    private string _entrySentence = "";

    /// <summary>The Shift side that came with a held key, while that key is given to the layer.</summary>
    private ShiftSide? _heldShift;

    /// <summary>What the last key in the layer window said, to say once the operator is back.</summary>
    private Action? _sayOnceBack;

    private long _gaveBackMs = long.MinValue;

    private bool IsTheLayerWindow(object window) => _layerWindow is { } session && ReferenceEquals(session.Window, window);

    /// <summary>
    /// The live layer is the layer window's. It may be Home's or a dialog's
    /// while the window has lost the keyboard and has not closed yet, and then
    /// the window neither closes it nor speaks for it.
    /// </summary>
    private bool TheWindowHasTheLayer =>
        _valueLayer != null && _layerWindow is { } session && ReferenceEquals(_liveLayerWindow, session.Window);

    /// <summary>Open a value layer. Every layer opens here, wherever it was asked for.</summary>
    private ValueSubLayer OpenValueLayer(ValueSubLayerDefinition def)
    {
        def.TakeEntrySentence = TakeEntrySentence;
        def.TakeClosingSentence = text => TakeClosingSentence(text, def.Id);
        var layer = ValueSubLayer.Enter(def);
        _valueLayer = layer;
        return layer;
    }

    private bool TakeEntrySentence(string text)
    {
        if (_openingForAnotherProgram)
        {
            // The window's element carries it, and the screen reader reads it on
            // landing there. If the bench finds that it does not, say it from
            // LayerSessionHost.Replay, in one line: the window has the keyboard then.
            _entrySentence = text;
            return true;
        }
        // Another layer opened from inside the window: the window takes its
        // name, and it is spoken as anywhere else.
        if (_layerWindow is { } session && ReferenceEquals(LayerWindowProbe(), session.Window)) session.Window.ShowLayer(text);
        return false;
    }

    private bool TakeClosingSentence(string text, string layerId)
    {
        if (_layerWindow is not { Ready: true } || !TheWindowHasTheLayer) return false;
        _sayOnceBack = string.IsNullOrEmpty(text) ? null : () => SayLayerClosing(text, layerId);
        return true;
    }

    /// <summary>Queued, not interrupting: the screen reader is naming the program the operator is back in.</summary>
    private static void SayLayerClosing(string text, string layerId) =>
        ScreenReaderOutput.Speak(text, SpeechIntent.Queue, VerbosityLevel.Terse, subject: SpeechSubject.ValueLayerStatus(layerId));

    /// <summary>A layer live on Home, or in the window from the last time, goes first, keeping its changes.</summary>
    private void CloseWhatIsLiveFirst()
    {
        _layerWindow?.Supersede();
        var layer = _valueLayer;
        _valueLayer = null;
        layer?.CloseForAnotherWindow();
    }

    private void OpenLayerWindow(SystemWideLayerRequest request)
    {
        _sayOnceBack = null;
        LayerWindowSession session;
        try
        {
            session = new LayerWindowSession(LayerWindowParts, request, new LayerSessionHost(this), _entrySentence);
        }
        catch (Exception ex)
        {
            _context.Trace("LayerWindow: it could not be made: " + ex.Message);
            SystemWideKeys.DropHeldKeys(request);
            DropArmedModes();
            SayLayerDidNotOpen();
            return;
        }
        _layerWindow = session;
        // Before it is shown, or the keyboard landing in it closes the layer (#846).
        _liveLayerWindow = session.Window;
        session.Open();
    }

    private void SayLayerDidNotOpen()
    {
        EarconPlayer.LeaderInvalidTone();
        // Once the reader has landed: the window may have come and gone.
        OnceTheReaderHasLanded(() => ScreenReaderOutput.Speak(
            Lexicon.Get("leader.systemwide.layer_did_not_open"), SpeechIntent.Interrupt,
            VerbosityLevel.Critical, subject: SpeechSubject.SystemWideLeaderRefusal));
    }

    /// <summary>
    /// Run a key pressed in the layer window, then see whether it was the last.
    /// What it said is kept: if the window goes now, the screen reader drops
    /// that sentence, and it is said again once the operator is back.
    /// </summary>
    /// <remarks>
    /// Before the layer has had the keys held for it, a key straight to the
    /// window is no key of the layer's: it would come out of order, or belong
    /// to an opening that is about to fail. Escape still stops a transmission.
    /// </remarks>
    /// <returns>True when nothing more may be done with the key.</returns>
    internal bool InTheLayerWindow(Keys pressed, Action key)
    {
        var session = _layerWindow!;
        if (!session.Ready)
        {
            if (IsEscape(pressed)) DialogTransmitKeys.EscapeStopsTransmitting();
            return true;
        }
        var layer = _valueLayer;
        try { KeepingWhatIsSaid(key); }
        catch
        {
            session.KeyFailed();
            throw;
        }
        return session.AfterKey(closedALayer: layer != null && _valueLayer == null);
    }

    private static bool IsEscape(Keys k) => (k & Keys.KeyCode) == Keys.Escape;

    private void KeepingWhatIsSaid(Action key)
    {
        _sayOnceBack = null;
        var session = _layerWindow!;
        int losses = session.KeyboardLosses;
        string? before = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        key();
        string? said = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        // A key that opened a list: what was said since is the list's own.
        if (_sayOnceBack != null || said == null || said == before || session.KeyboardLosses != losses) return;
        _sayOnceBack = () => ScreenReaderOutput.Speak(said, SpeechIntent.Queue, VerbosityLevel.Critical,
            subject: SpeechSubject.LayerWindowAnswer);
    }

    /// <summary>
    /// A key held back while the window was coming, given to the layer and to
    /// nothing else. Escape stops a transmission first, as it does in every
    /// window of ours. Push to talk is not offered this key at all, so nothing
    /// held can key the radio.
    /// </summary>
    private void ReplayHeldKey(Keys k)
    {
        if (IsEscape(k) && (DialogTransmitKeys.EscapeStopsTransmitting() || _context.GetRigControl()?.Transmit == true))
        {
            DropArmedModes();
            return;
        }
        WithKeyRepeat(false, () => DoCommand(k, fromDialog: true));
    }

    /// <summary>The foreground went back to the other program a moment ago, and its reader is still landing.</summary>
    private bool JustGaveBack =>
        _gaveBackMs != long.MinValue && SystemWideKeys.BridgeClockMs() - _gaveBackMs < LayerActiveDelay.TotalMilliseconds;

    private sealed class LayerSessionHost : ILayerSessionHost
    {
        private readonly KeyCommands _keys;

        internal LayerSessionHost(KeyCommands keys) => _keys = keys;

        public bool InUse => _keys._valueLayer != null
            ? _keys.TheWindowHasTheLayer
            : _keys._leaderKeyActive || _keys._leaderHelpArmed;

        public void Replay(IReadOnlyList<SystemWideHeldKey> held)
        {
            int next = 0;
            try
            {
                for (; next < held.Count; next++)
                {
                    // The one before closed the layer, or opened a list over
                    // it that has only now closed: the rest are dropped.
                    if (!_keys.TheWindowHasTheLayer || _keys._layerWindow is not { KeyboardLosses: 0 } session) break;
                    var press = held[next];
                    if (press.Key == (Keys.Alt | Keys.F4))
                    {
                        session.CloseForOperator();
                        continue;
                    }
                    _keys._heldShift = press.Shift;
                    _keys.KeepingWhatIsSaid(() => _keys.ReplayHeldKey(press.Key));
                }
            }
            finally
            {
                _keys._heldShift = null;
                // Dropped or not, an Escape stops a transmission.
                if (held.Skip(next).Any(press => IsEscape(press.Key))) DialogTransmitKeys.EscapeStopsTransmitting();
            }
        }

        public void CloseLayer()
        {
            _keys.ReleaseOneShotWaits("the layer window is closing");
            var layer = _keys._valueLayer;
            _keys._valueLayer = null;
            try { layer?.CloseForAnotherWindow(); }
            finally { _keys._sayOnceBack = null; }   // its closing tone alone
        }

        public void SessionEnded(bool gaveBack)
        {
            _keys._layerWindow = null;
            var say = _keys._sayOnceBack;
            _keys._sayOnceBack = null;
            if (!gaveBack) return;
            _keys._gaveBackMs = SystemWideKeys.BridgeClockMs();
            if (say != null) _keys.OnceTheReaderHasLanded(say);
        }

        public void DidNotOpen()
        {
            // Nothing on the radio has changed: the layer had only just opened.
            if (InUse) _keys.DropArmedModes();
            _keys._layerWindow = null;
            _keys.SayLayerDidNotOpen();
        }
    }
}
