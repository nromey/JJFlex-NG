using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Radios;
using Xunit;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf.Tests;

/// <summary>
/// A JJ key layer opened from another program (#749), from the door key in the
/// real decider, through the real <see cref="KeyCommands"/> and its real audio
/// layer, to the foreground going back. The window, the desktop, the clock and
/// the timers are pretend ones.
/// </summary>
/// <remarks>
/// Windowless, and nothing here reads the keyboard at the desk: the keys go to
/// the decider, not to the hook's callback. What Windows and the screen readers
/// really do is the bench's; the real window is
/// <c>LayerWindowRealizedTests</c>, through <c>tools/deskrun</c>.
/// </remarks>
public sealed class LayerWindowSessionTests : IDisposable
{
    private static readonly IntPtr Layer = 10, Logger = 20, Elsewhere = 30;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly SystemWideKeyDecider Decider =
        (SystemWideKeyDecider)typeof(SystemWideKeys).GetField("_decider", Hidden)!.GetValue(null)!;

    /// <summary>The window, the desktop, and everything that happened to either, in order.</summary>
    private sealed class Stage : ILayerDesktop, ILayerWindow
    {
        public readonly List<string> Did = new();
        public readonly List<string> Named = new();
        public readonly HashSet<IntPtr> Hung = new();
        public Action? OnShow, OnAttach, OnRaise;
        public Func<int, bool>? OnHungLook;
        public int HungLooks, FocusTries;
        public bool RaiseWorks = true, FocusArrives = true, OwnsOne, BackThrows;

        /// <summary>Runs before each look at the foreground, which may be a slow one.</summary>
        public Action? OnForegroundLook;
        private IntPtr _front = Logger;
        public IntPtr ForegroundWindow { get { OnForegroundLook?.Invoke(); return _front; } set => _front = value; }
        public IntPtr FocusWindow => ForegroundWindow;
        public bool ElementHasFocus => FocusArrives && ForegroundWindow == Layer;
        public IntPtr Handle => Layer;
        public bool HandlesAudioCheckEscape => false;
        public event EventHandler? Deactivated;
        public event EventHandler? Closed;
        public event EventHandler? ClosedByOperator;

        public bool IsWindow(IntPtr w) => true;
        public bool IsHung(IntPtr w) => OnHungLook?.Invoke(++HungLooks) ?? Hung.Contains(w);
        public bool OwnsOpenWindow(IntPtr w) => OwnsOne;
        /// <summary>As RaiseOver does it: attached first, then asked, then raised.</summary>
        public void RaiseAttached(IntPtr w, Func<bool> stillWanted) { OnAttach?.Invoke(); if (!stillWanted()) return; Did.Add("raise"); if (RaiseWorks) ForegroundWindow = w; OnRaise?.Invoke(); }
        public bool SetForeground(IntPtr w) { Did.Add("back to " + w); if (BackThrows) throw new InvalidOperationException("test"); Leave(w); return true; }
        public void TakeFocus() => FocusTries++;
        public void ShowForKeys() { Did.Add("show"); OnShow?.Invoke(); }
        public void ShowLayer(string sentence) => Named.Add(sentence);
        public void Close() { Did.Add("close"); Closed?.Invoke(this, EventArgs.Empty); }

        public void Leave(IntPtr to) { ForegroundWindow = to; Deactivated?.Invoke(this, EventArgs.Empty); }
        public void OperatorCloses() => ClosedByOperator?.Invoke(this, EventArgs.Empty);
    }

    private readonly Stage _stage = new();
    private readonly List<Action> _idle = new();
    private readonly List<Action> _ticking = new();
    private readonly FlexBase _rig;
    private readonly KeyCommands _commands;
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private readonly Func<long> _clockWas = SystemWideKeys.BridgeClockMs;
    private readonly Action<Keys, bool, SystemWideLayerRequest?>? _leaderWas = SystemWideKeys.LeaderKey;
    private readonly Action<bool>? _pttWas = DialogTransmitKeys.PttEdge;
    private readonly Func<bool>? _unkeyWas = DialogTransmitKeys.EscapeUnkey;
    private readonly Func<bool>? _checkWas = DialogTransmitKeys.SessionOwnsTransmitter;
    private readonly Func<IReadOnlyList<uint>> _keysDownWere = SystemWideKeys.KeysDownNow;
    private uint[] _keysDown = Array.Empty<uint>();
    private int _unkeyed;
    private long _now = 1_000_000;
    private bool _radio = true;
    private Action? _rigAsked;

    public LayerWindowSessionTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        Lexicon.Load(Lexicon.Partitions);
        SpeechStateReset.Now();
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _commands = new KeyCommands(new KeyCommandContext { GetRigControl = () => { _rigAsked?.Invoke(); return _radio ? _rig : null; }, GetPower = () => _radio }, setDefault: true)
        {
            LayerWindowProbe = () => _stage.ForegroundWindow == Layer ? _stage : null,
        };
        _commands.LayerWindowParts = new LayerWindowParts
        {
            Desktop = _stage,
            NewWindow = sentence => { _stage.Named.Add(sentence); return _stage; },
            WhenIdle = _idle.Add,
            Every = (_, tick) => { _ticking.Add(tick); return () => _ticking.Remove(tick); },
            WarmUp = () => { },
        };
        DialogTransmitKeys.PttEdge = down => _stage.Did.Add("PTT " + down);
        DialogTransmitKeys.EscapeUnkey = () => false;
        DialogTransmitKeys.SessionOwnsTransmitter = () => false;
        SystemWideKeys.BridgeClockMs = () => _now;
        SystemWideKeys.KeysDownNow = () => _keysDown;
        SystemWideKeys.LeaderKey = (k, outside, request) => _commands.RunSystemWideLeaderKey(k, outside, request);
        Decider.Reset();
        SystemWideKeys.Apply(SystemWideKeySet.Defaults);
        SystemWideKeys.HoldKeysForLayerWindow();
    }

    public void Dispose()
    {
        Decider.LayerDoors = new HashSet<Keys>();
        Decider.Reset();
        Lift(Keys.Space);
        SystemWideKeys.Apply(_keysWere);
        SystemWideKeys.BridgeClockMs = _clockWas;
        SystemWideKeys.KeysDownNow = _keysDownWere;
        SystemWideKeys.LeaderKey = _leaderWas;
        DialogTransmitKeys.PttEdge = _pttWas;
        DialogTransmitKeys.EscapeUnkey = _unkeyWas;
        DialogTransmitKeys.SessionOwnsTransmitter = _checkWas;
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        SpeechStateReset.Now();
        _rig.Dispose();
    }

    // ── the operator's hands ──

    private SystemWideDecision Hook(Keys chord, bool down)
    {
        Decider.NoteMoment(_now, _stage.ForegroundWindow != Layer, ShiftSide.None, _stage.ForegroundWindow);
        return Decider.Decide((uint)(chord & Keys.KeyCode), down, down
            ? new SystemWideModifiers((chord & Keys.Control) != 0, (chord & Keys.Alt) != 0, (chord & Keys.Shift) != 0)
            : default);
    }

    /// <summary>The JJ key and a second key in the other program, not yet dispatched.</summary>
    private SystemWideDecision JjThen(Keys chord)
    {
        Assert.Equal(SystemWideAction.LeaderArmed, Hook(Keys.J | Keys.Control | Keys.Shift, true).Action);
        Lift(Keys.J);
        var decision = Hook(chord, true);
        Assert.Equal(SystemWideAction.LeaderKey, decision.Action);
        Lift(chord);
        return decision;
    }

    private void Lift(Keys key) => Hook(key, false);

    /// <summary>Typed while the window was on its way: kept from the other program.</summary>
    private void Meanwhile(params Keys[] chords)
    {
        foreach (var chord in chords)
        {
            Assert.True(Hook(chord, true).Swallow, chord + " reached the other program");
            Lift(chord);
        }
    }

    private static void Dispatch(SystemWideDecision door) =>
        typeof(SystemWideKeys).GetMethod("DispatchLeaderKey", Hidden)!.Invoke(null, new object[] { door });

    private void OpenAudioLayer(params Keys[] meanwhile)
    {
        var door = JjThen(Keys.A);
        Meanwhile(meanwhile);
        Dispatch(door);
    }

    /// <summary>A key in the window, as <c>AnyWindowPreviewKeyDown</c> brings it.</summary>
    private bool Press(Keys k) => _commands.InTheLayerWindow(k, () => _commands.DoCommand(k, fromDialog: true));

    private void AllQuiet()
    {
        while (_idle.Count > 0) { var next = _idle[0]; _idle.RemoveAt(0); next(); }
    }

    private void Tick() { foreach (var tick in _ticking.ToArray()) tick(); }

    private static List<string> SaidDuring(Action act)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        act();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private void AssertOver(params string[] did)
    {
        Assert.Null(_commands.LiveValueLayer);
        Assert.Null(_commands.LayerWindowOpen);
        Assert.Empty(_ticking);
        Assert.Equal(did, _stage.Did);
    }

    // ── opening ──

    [Fact]
    public void It_opens_stamped_with_its_window_named_by_its_sentence_and_stays()
    {
        object? stampedAtShow = null;
        _stage.OnShow = () => stampedAtShow = _commands.LiveLayerWindow;

        var said = SaidDuring(() => OpenAudioLayer());
        AllQuiet();
        Tick();

        Assert.Same(_stage, stampedAtShow);
        Assert.NotNull(_commands.LiveValueLayer);
        Assert.True(_commands.LayerWindowOpen!.Ready);
        Assert.Equal(new[] { "show", "raise" }, _stage.Did);
        // Once, and by the window: our own speech would be cut by the reader.
        Assert.NotEmpty(Assert.Single(_stage.Named));
        Assert.DoesNotContain(_stage.Named[0], said);
    }

    [Fact]
    public void The_same_sentence_is_spoken_by_us_where_no_window_opens()
    {
        // Positive control for the test above.
        var said = SaidDuring(() => _commands.EnterAudioLayer(onPan: false));
        _commands.DoCommand(Keys.Escape, fromDialog: false);
        OpenAudioLayer();
        Assert.Contains(_stage.Named[0], said);
    }

    [Fact]
    public void The_keys_typed_meanwhile_reach_the_layer_in_order()
    {
        OpenAudioLayer(Keys.X, Keys.D);
        Assert.Equal("vox-delay", _commands.LiveValueLayer!.CurrentTarget?.Id);
        Assert.True(_commands.LayerWindowOpen!.Ready);
    }

    [Fact]
    public void A_held_key_that_closes_the_layer_ends_it_and_the_rest_are_dropped()
    {
        // Let on, the last two would open the layer again behind the operator's back.
        OpenAudioLayer(Keys.X, Keys.Enter, Keys.J | Keys.Control, Keys.A);
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Fact]
    public void A_held_key_that_opens_a_list_does_not_leave_the_rest_to_act_when_the_list_closes()
    {
        bool opened = false;
        _rigAsked = () =>
        {
            if (opened || _commands.LayerWindowOpen is not { Ready: true }) return;
            opened = _stage.OwnsOne = true;   // stands in for H, whose list runs until it is closed
            _stage.Leave(Elsewhere);
            _stage.OwnsOne = false;
            _stage.ForegroundWindow = Layer;
        };
        OpenAudioLayer(Keys.X, Keys.D);
        Assert.True(opened);
        Assert.Equal("vox-gain", _commands.LiveValueLayer!.CurrentTarget?.Id);
    }

    [Fact]
    public void Nothing_held_can_key_the_radio()
    {
        // Ctrl+Space is push to talk in every window of ours, this one included,
        // but only as a press the window sees.
        OpenAudioLayer(Keys.Space | Keys.Control, Keys.Space | Keys.Shift, Keys.Space, Keys.Space | Keys.Control);
        Assert.DoesNotContain(_stage.Did, d => d.StartsWith("PTT", StringComparison.Ordinal));
    }

    /// <summary>
    /// Escape at the hook while the bridge is open. Returned is what the hook
    /// then posts (in that order: <c>LayerKeyBridgeTests</c>).
    /// </summary>
    private Action EscapeAtTheHook()
    {
        var d = Hook(Keys.Escape, true);
        Assert.True(d.Swallow);
        Assert.Equal(SystemWideAction.LayerCalledOff, d.Action);
        return () =>
        {
            DialogTransmitKeys.EscapeStopsTransmitting();
            _commands.CallOffLayer(d.Request!);
        };
    }

    [Theory]
    [InlineData("before the door is dealt with")]
    [InlineData("the window on its way")]
    [InlineData("and the window's own look comes first")]
    public void Escape_before_the_window_has_the_keyboard_calls_the_layer_off_quietly(string when)
    {
        _stage.RaiseWorks = false;
        var door = JjThen(Keys.A);
        Meanwhile(Keys.X);
        bool shown = when != "before the door is dealt with";
        var said = SaidDuring(() =>
        {
            if (shown) Dispatch(door);
            var posted = EscapeAtTheHook();
            Assert.False(Hook(Keys.D, true).Swallow, "a key after it was still held");
            Lift(Keys.D);
            if (!shown) Dispatch(door);
            if (when == "and the window's own look comes first")
            {
                _stage.ForegroundWindow = Layer;
                Tick();
            }
            posted();
            Assert.Null(_commands.LayerWindowOpen);   // there and then, not at its next look
            _now += SystemWideKeyBridge.BridgeMs;
            Tick();
        });
        Assert.Empty(said);
        Assert.Null(_commands.LiveValueLayer);
        Assert.Null(_commands.LayerWindowOpen);
        Assert.Empty(_ticking);
        Assert.Equal(shown, _stage.Did.Contains("show"));
        Assert.Equal(shown, _stage.Did.Contains("close"));
        Assert.True(Hook(Keys.Escape, true).Swallow, "its repeat reached the other program");
        Assert.True(Hook(Keys.Escape, false).Swallow);
        Assert.False(Hook(Keys.Escape, true).Swallow);
    }

    [Fact]
    public void Calling_off_a_layer_that_never_came_leaves_the_one_on_Home_alone()
    {
        _commands.EnterAudioLayer(onPan: false);
        var onHome = _commands.LiveValueLayer;
        var door = JjThen(Keys.A);
        var posted = EscapeAtTheHook();
        Dispatch(door);
        posted();
        Assert.Same(onHome, _commands.LiveValueLayer);
        Assert.True(onHome!.IsLive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_was_slow_to_show_does_not_come_forward(bool calledOff)
    {
        // Showing it did not take the keyboard, and the operator has gone on.
        _stage.OnShow = () =>
        {
            if (calledOff) EscapeAtTheHook();
            else _now += SystemWideKeyBridge.BridgeMs;
        };
        var said = SaidDuring(() => OpenAudioLayer());
        AssertOver("show", "close");
        Assert.Equal(Logger, _stage.ForegroundWindow);
        Assert.Equal(calledOff ? 0 : 1, said.Count);
    }

    [Theory]
    [InlineData("hung look")]
    [InlineData("attaching")]
    [InlineData("raise")]
    [InlineData("next look")]
    public void Escape_while_the_window_is_being_brought_forward_goes_no_further(string during)
    {
        Action posted = static () => { };
        if (during == "hung look")
            _stage.OnHungLook = look => { if (look == 2) posted = EscapeAtTheHook(); return false; };
        else
        {
            _stage.RaiseWorks = false;
            if (during == "attaching") _stage.OnAttach = () => posted = EscapeAtTheHook();
            if (during == "raise") _stage.OnRaise = () => posted = EscapeAtTheHook();
        }
        var said = SaidDuring(() =>
        {
            OpenAudioLayer();
            if (during == "next look")
            {
                Assert.Equal(1, _stage.FocusTries);
                _stage.ForegroundWindow = Layer;
                _stage.FocusArrives = false;
                Tick();
                Assert.Equal(2, _stage.FocusTries);   // positive control: a wanted one is tried again
                posted = EscapeAtTheHook();
                Tick();
            }
            Assert.Null(_commands.LayerWindowOpen);   // before the posted half of Escape
            posted();
        });
        Assert.Empty(said);
        Assert.Empty(_ticking);
        Assert.Equal(during == "next look" ? 2 : 0, _stage.FocusTries);
        Assert.Equal(during is "raise" or "next look", _stage.Did.Contains("raise"));
        Assert.Equal(Logger, _stage.ForegroundWindow);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_window_Windows_brings_forward_too_late_is_not_focused_and_goes_at_once(bool calledOff)
    {
        _stage.RaiseWorks = _stage.FocusArrives = false;
        var said = SaidDuring(() =>
        {
            OpenAudioLayer();
            Assert.Equal(1, _stage.FocusTries);
            int looks = 0;
            _stage.OnForegroundLook = () =>
            {
                if (++looks != 2) return;   // the first is whether it has the keyboard
                if (calledOff) EscapeAtTheHook();
                else _now += SystemWideKeyBridge.BridgeMs;
                _stage.ForegroundWindow = Layer;
            };
            Tick();
            Assert.True(looks >= 2);
        });
        Assert.Equal(1, _stage.FocusTries);
        AssertOver("show", "raise", "back to 20", "close");
        Assert.Equal(calledOff ? 0 : 1, said.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_cannot_be_made_is_only_mentioned_to_somebody_still_waiting(bool calledOff)
    {
        _commands.LayerWindowParts.NewWindow = _ =>
        {
            if (calledOff) EscapeAtTheHook();
            throw new InvalidOperationException("test");
        };
        Assert.Equal(calledOff ? 0 : 1, SaidDuring(() => OpenAudioLayer()).Count);
    }

    [Fact]
    public void A_layer_that_will_not_close_for_the_next_one_leaves_no_keys_held()
    {
        _commands.EnterAudioLayer(onPan: false);
        var def = (ValueSubLayerDefinition)typeof(ValueSubLayer).GetField("_def", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(_commands.LiveValueLayer)!;
        def.Exited = _ => throw new InvalidOperationException("test");
        var door = JjThen(Keys.A);
        Assert.ThrowsAny<Exception>(() => Dispatch(door));
        Assert.False(Hook(Keys.X, true).Swallow);
    }

    [Fact]
    public void A_layer_live_on_Home_closes_first_keeping_its_changes()
    {
        _commands.EnterAudioLayer(onPan: false);
        var onHome = _commands.LiveValueLayer;
        OpenAudioLayer();
        Assert.False(onHome!.IsLive);
        Assert.NotNull(_commands.LiveValueLayer);
        Assert.NotSame(onHome, _commands.LiveValueLayer);
        Assert.Same(_stage, _commands.LiveLayerWindow);
    }

    [Fact]
    public void Where_no_layer_opens_there_is_no_window_and_the_typing_is_the_operators_again()
    {
        _radio = false;
        var door = JjThen(Keys.A);
        Assert.True(Decider.HoldingAt(_now));   // positive control
        Dispatch(door);
        Assert.False(Decider.HoldingAt(_now));
        AssertOver();
        Assert.False(Hook(Keys.X, true).Swallow);
    }

    [Fact]
    public void It_waits_half_a_second_for_the_keyboard_and_then_says_that_the_layer_did_not_open()
    {
        _stage.RaiseWorks = false;
        var door = JjThen(Keys.A);
        Meanwhile(Keys.X);
        var said = SaidDuring(() =>
        {
            Dispatch(door);
            _now += SystemWideKeyBridge.BridgeMs - 1;
            Tick();
        });
        Assert.Empty(said);
        Assert.NotNull(_commands.LiveValueLayer);

        _now += 1;
        said = SaidDuring(Tick);

        AssertOver("show", "raise", "close");
        Assert.Equal(new[] { Lexicon.Get("leader.systemwide.layer_did_not_open") }, said);
        Assert.False(Hook(Keys.D, true).Swallow);
    }

    [Fact]
    public void Windows_bringing_it_forward_a_little_late_is_in_time()
    {
        _stage.RaiseWorks = false;
        OpenAudioLayer(Keys.X);
        Assert.False(_commands.LayerWindowOpen!.Ready);
        _now += 300;
        _stage.ForegroundWindow = Layer;
        Tick();
        Assert.True(_commands.LayerWindowOpen!.Ready);
        Assert.Equal("vox-gain", _commands.LiveValueLayer!.CurrentTarget?.Id);
    }

    [Fact]
    public void The_keyboard_arriving_after_the_half_second_is_too_late()
    {
        _stage.RaiseWorks = false;
        OpenAudioLayer(Keys.X);
        _now += SystemWideKeyBridge.BridgeMs;
        _stage.ForegroundWindow = Layer;
        Tick();
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Fact]
    public void Over_a_program_that_has_stopped_answering_no_window_is_shown()
    {
        _stage.Hung.Add(Logger);
        var said = SaidDuring(() => OpenAudioLayer(Keys.X));
        AssertOver("close");
        Assert.Equal(new[] { Lexicon.Get("leader.systemwide.layer_did_not_open") }, said);
        Assert.False(Hook(Keys.D, true).Swallow);   // well inside the half second
    }

    // ── staying and going ──

    [Theory]
    [InlineData(Keys.Enter)]
    [InlineData(Keys.Escape)]
    public void Enter_and_Escape_give_the_foreground_back_before_the_window_goes_and_then_say_the_closing(Keys key)
    {
        OpenAudioLayer();
        bool closed = false;
        var said = SaidDuring(() => closed = Press(key));
        Assert.True(closed);
        AssertOver("show", "raise", "back to 20", "close");
        string sentence = Assert.Single(said);

        // The very sentence the layer inside the app closes with.
        _commands.EnterAudioLayer(onPan: false);
        Assert.Contains(sentence, SaidDuring(() => _commands.DoCommand(key, fromDialog: false)));
    }

    [Fact]
    public void Ten_seconds_without_a_key_close_it_with_the_tone_alone_and_every_key_starts_them_again()
    {
        OpenAudioLayer();
        var layer = _commands.LiveValueLayer;
        _now += SystemWideLayerTimeout.TimeoutMs - 1;
        Tick();
        Press(Keys.X);
        _now += SystemWideLayerTimeout.TimeoutMs - 1;
        Tick();
        Assert.True(layer!.IsLive);

        _now += 1;
        var said = SaidDuring(Tick);
        Assert.Empty(said);
        Assert.False(layer.IsLive);
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Fact]
    public void A_list_opened_from_it_holds_the_ten_seconds_and_the_window()
    {
        OpenAudioLayer();
        _stage.OwnsOne = true;
        _stage.Leave(Elsewhere);   // the list has the keyboard
        AllQuiet();
        _now += 10 * SystemWideLayerTimeout.TimeoutMs;
        Tick();
        Assert.True(_commands.LayerWindowOpen!.Ready);

        _stage.OwnsOne = false;
        _stage.ForegroundWindow = Layer;
        _now += SystemWideLayerTimeout.TimeoutMs - 1;
        Tick();
        Assert.NotNull(_commands.LiveValueLayer);
        _now += 1;
        Tick();
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Fact]
    public void Going_elsewhere_closes_it_at_once_and_hands_nothing_back()
    {
        OpenAudioLayer();
        var layer = _commands.LiveValueLayer;
        var said = SaidDuring(() => { _stage.Leave(Elsewhere); AllQuiet(); });
        Assert.False(layer!.IsLive);
        AssertOver("show", "raise", "close");
        Assert.Empty(said);
        Assert.Equal(Elsewhere, _stage.ForegroundWindow);
    }

    [Fact]
    public void A_dialog_of_ours_closes_the_layer_and_keeps_the_keyboard()
    {
        OpenAudioLayer();
        _stage.Leave(Elsewhere);
        Assert.True(_commands.LetGoOfLayerOutsideItsWindow(new object(), windowIsHelpSurface: false, "test"));
        AllQuiet();
        AssertOver("show", "raise", "close");
    }

    [Fact]
    public void Alt_F4_closes_the_layer_and_gives_the_foreground_back()
    {
        OpenAudioLayer();
        _stage.OperatorCloses();
        // It closes by itself; closing it again inside its own closing would throw.
        AssertOver("show", "raise", "back to 20");
    }

    [Fact]
    public void The_JJ_key_inside_it_waits_there_and_another_layer_takes_over_the_same_window()
    {
        OpenAudioLayer();
        Assert.False(Press(Keys.J | Keys.Control));
        AllQuiet();
        Tick();
        Assert.True(_commands.LayerWindowOpen!.Ready);
        Assert.Null(_commands.LiveValueLayer);

        var said = SaidDuring(() => Press(Keys.A));
        AllQuiet();
        Assert.NotNull(_commands.LiveValueLayer);
        Assert.Same(_stage, _commands.LiveLayerWindow);
        Assert.Equal(2, _stage.Named.Count);
        Assert.Contains(_stage.Named[1], said);
        Assert.Equal(new[] { "show", "raise" }, _stage.Did);
    }

    [Fact]
    public void What_the_last_key_in_it_said_is_said_again_once_the_operator_is_back()
    {
        OpenAudioLayer();
        Press(Keys.J | Keys.Control);
        var said = SaidDuring(() =>
        {
            _commands.InTheLayerWindow(Keys.Escape, () =>
            {
                _commands.DoCommand(Keys.Escape, fromDialog: true);
                ScreenReaderOutput.Speak("the answer", VerbosityLevel.Critical, true);
            });
            _stage.Did.Add("quiet");
            ScreenReaderOutput.Speak("something between", VerbosityLevel.Critical, true);
            AllQuiet();
        });
        AssertOver("show", "raise", "quiet", "back to 20", "close");
        Assert.Equal(new[] { "the answer", "something between", "the answer" }, said.TakeLast(3));
    }

    [Fact]
    public void Another_door_pressed_elsewhere_ends_the_first_visit_and_starts_a_second()
    {
        OpenAudioLayer();
        var first = _commands.LiveValueLayer;
        _stage.ForegroundWindow = Elsewhere;   // and nothing has told us yet
        OpenAudioLayer();
        Assert.False(first!.IsLive);
        Assert.True(_commands.LayerWindowOpen!.Ready);
        Assert.Equal(new[] { "show", "raise", "close", "show", "raise" }, _stage.Did);
        Press(Keys.Enter);
        Assert.Equal(Elsewhere, _stage.ForegroundWindow);
    }

    // ── the keys still down ──

    [Fact]
    public void A_held_arrow_goes_on_in_the_window_and_stops_being_let_through_when_the_window_goes()
    {
        var door = JjThen(Keys.A);
        Assert.True(Hook(Keys.Up, true).Swallow);
        Dispatch(door);
        Assert.False(Hook(Keys.Up, true).Swallow);   // its repeat, into our window

        Press(Keys.Enter);
        Assert.Equal(Logger, _stage.ForegroundWindow);
        Assert.True(Hook(Keys.Up, true).Swallow);    // its repeat, over the logger
        Lift(Keys.Up);
        Assert.False(Hook(Keys.Up, true).Swallow);   // a new press is the logger's
    }

    /// <summary>A key pressed in the window and not let go: the hook passes it, and Windows calls it down.</summary>
    private void HoldInTheWindow(Keys chord)
    {
        Assert.False(Hook(chord, true).Swallow);
        _keysDown = new[] { (uint)(chord & Keys.KeyCode) };
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("Escape")]
    [InlineData("ten seconds")]
    [InlineData("closed")]
    [InlineData("elsewhere")]
    [InlineData("a key that throws")]
    public void A_key_pressed_in_the_window_and_still_down_does_not_run_on_into_the_other_program(string ending)
    {
        OpenAudioLayer();
        Keys key = ending switch { "Enter" => Keys.Enter, "Escape" => Keys.Escape, _ => Keys.Right };
        HoldInTheWindow(key);
        switch (ending)
        {
            case "Enter" or "Escape": Press(key); break;
            case "ten seconds": _now += SystemWideLayerTimeout.TimeoutMs; Tick(); break;
            case "closed": _stage.OperatorCloses(); break;
            case "elsewhere": _stage.Leave(Elsewhere); break;
            default:
                Assert.Throws<InvalidOperationException>(() => _commands.InTheLayerWindow(key, () => throw new InvalidOperationException()));
                break;
        }
        Assert.True(Hook(key, true).Swallow, "its repeat reached the other program");
        AllQuiet();
        Assert.Null(_commands.LayerWindowOpen);
        Assert.True(Hook(key, true).Swallow, "its repeat reached the other program");
        // Windows saw it go down in our window, so Windows is told that it came up.
        Assert.False(Hook(key, false).Swallow);
        Assert.False(Hook(key, true).Swallow);
        Assert.False(Hook(key, false).Swallow);
    }

    [Fact]
    public void Push_to_talk_held_while_the_visit_ends_is_still_let_go_by_its_own_key()
    {
        OpenAudioLayer();
        Assert.Equal(SystemWideAction.PttDown, Hook(Keys.Space | Keys.Control | Keys.Alt, true).Action);
        _keysDown = new[] { (uint)Keys.Space };
        Press(Keys.Enter);
        Assert.True(Hook(Keys.Space | Keys.Control | Keys.Alt, true).Swallow);
        Assert.Equal(SystemWideAction.PttUp, Hook(Keys.Space, false).Action);
    }

    [Fact]
    public void The_keys_down_in_another_program_are_not_taken_from_it()
    {
        OpenAudioLayer();
        _stage.ForegroundWindow = Elsewhere;   // and nothing has told us yet
        HoldInTheWindow(Keys.Right);           // the other program's, in truth
        _commands.LayerWindowOpen!.Poll();
        Assert.Null(_commands.LayerWindowOpen);
        Assert.False(Hook(Keys.Right, true).Swallow);
    }

    // ── too late, and gone wrong ──

    [Fact]
    public void A_door_that_is_dealt_with_too_late_opens_nothing_and_leaves_the_layer_on_Home_alone()
    {
        _commands.EnterAudioLayer(onPan: false);
        var onHome = _commands.LiveValueLayer;
        var door = JjThen(Keys.A);
        Meanwhile(Keys.X);
        _now += SystemWideKeyBridge.BridgeMs;
        var said = SaidDuring(() => Dispatch(door));
        Assert.Empty(_stage.Did);
        Assert.Empty(_stage.Named);
        Assert.Null(_commands.LayerWindowOpen);
        Assert.Same(onHome, _commands.LiveValueLayer);
        Assert.Equal(new[] { Lexicon.Get("leader.systemwide.layer_did_not_open") }, said);
    }

    [Fact]
    public void A_layer_that_took_too_long_to_open_is_never_shown()
    {
        var door = JjThen(Keys.A);
        _rigAsked = () => _now += SystemWideKeyBridge.BridgeMs;
        Dispatch(door);
        AssertOver("close");
    }

    [Fact]
    public void A_key_straight_to_the_window_before_it_is_ready_is_not_the_layers()
    {
        DialogTransmitKeys.EscapeUnkey = () => ++_unkeyed > 0;
        _stage.RaiseWorks = false;
        OpenAudioLayer();
        _stage.ForegroundWindow = Layer;
        var target = _commands.LiveValueLayer!.CurrentTarget?.Id;
        Assert.True(Press(Keys.X));
        Assert.Equal(target, _commands.LiveValueLayer!.CurrentTarget?.Id);
        Assert.Equal(0, _unkeyed);
        Assert.True(Press(Keys.Escape));
        Assert.Equal(1, _unkeyed);
        Assert.NotNull(_commands.LiveValueLayer);

        Tick();
        Press(Keys.X);
        Assert.Equal("vox-gain", _commands.LiveValueLayer!.CurrentTarget?.Id);   // positive control
    }

    [Fact]
    public void Closed_before_it_was_ready_it_holds_no_more_keys()
    {
        _stage.RaiseWorks = false;
        OpenAudioLayer();
        Assert.True(Decider.HoldingAt(_now));
        _stage.OperatorCloses();
        Assert.False(Hook(Keys.X, true).Swallow);
        AssertOver("show", "raise");
    }

    [Fact]
    public void An_opening_overtaken_by_the_next_door_leaves_that_ones_keys_alone()
    {
        _stage.RaiseWorks = false;
        OpenAudioLayer();
        _now += SystemWideKeyBridge.BridgeMs;   // and the look that would have ended it has not come
        _stage.RaiseWorks = true;
        OpenAudioLayer(Keys.X);
        Assert.True(_commands.LayerWindowOpen!.Ready);
        Assert.Equal("vox-gain", _commands.LiveValueLayer!.CurrentTarget?.Id);
    }

    [Fact]
    public void Alt_F4_held_meanwhile_closes_the_window_as_it_would_have()
    {
        OpenAudioLayer(Keys.F4 | Keys.Alt, Keys.J | Keys.Control);
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_step_of_the_ending_that_fails_leaves_neither_the_window_nor_the_keys_behind(bool opening)
    {
        _stage.BackThrows = true;
        _stage.RaiseWorks = !opening;
        OpenAudioLayer();
        if (opening)
        {
            _now += SystemWideKeyBridge.BridgeMs;
            _stage.ForegroundWindow = Layer;
            Tick();
        }
        else
        {
            SystemWideKeys.KeysDownNow = () => throw new InvalidOperationException("test");
            Press(Keys.Enter);
        }
        AssertOver("show", "raise", "back to 20", "close");
        Assert.False(Hook(Keys.X, true).Swallow);
    }

    [Fact]
    public void A_held_key_that_throws_ends_the_visit()
    {
        _rigAsked = () => { if (_commands.LayerWindowOpen is { Ready: true }) throw new InvalidOperationException("test"); };
        var door = JjThen(Keys.A);
        Meanwhile(Keys.X);
        Assert.ThrowsAny<Exception>(() => Dispatch(door));
        _rigAsked = null;
        AssertOver("show", "raise", "back to 20", "close");
    }

    [Fact]
    public void A_visit_the_operator_has_left_neither_closes_nor_speaks_for_a_newer_layer()
    {
        OpenAudioLayer();
        _stage.Leave(Elsewhere);   // Home has the keyboard, and the window has not closed yet
        _commands.LetGoOfLayerOutsideItsWindow(null, windowIsHelpSurface: false, "test");
        _commands.EnterAudioLayer(onPan: false);
        Assert.Single(_stage.Named);   // the window did not take its name
        // Said there and then, not kept for the window's end.
        Assert.NotEmpty(SaidDuring(() => _commands.DoCommand(Keys.Escape, fromDialog: false)));
        _commands.EnterAudioLayer(onPan: false);
        var onHome = _commands.LiveValueLayer;
        AllQuiet();
        Assert.Null(_commands.LayerWindowOpen);
        Assert.Contains("close", _stage.Did);
        Assert.Same(onHome, _commands.LiveValueLayer);
        Assert.True(onHome!.IsLive);
    }

    [Fact]
    public void The_bridge_counts_time_asleep()
    {
        Assert.Equal(typeof(SleepInclusiveClock).GetMethod(nameof(SleepInclusiveClock.NowMs)), _clockWas.Method);
        string source = System.IO.File.ReadAllText(System.IO.Path.Combine(
            Infrastructure.RepoPaths.RequireRoot(), "JJFlexWpf", "SystemWideKeys.cs"));
        Assert.Contains("_decider.HoldingAt(bridgeNow)", source, StringComparison.Ordinal);
        Assert.Contains("_decider.NoteMoment(bridgeNow,", source, StringComparison.Ordinal);
        Assert.Contains("long bridgeNow = BridgeClockMs();", source, StringComparison.Ordinal);

        // The window's own readings.
        _stage.RaiseWorks = false;
        OpenAudioLayer(Keys.X);
        _now += 60_000;
        _stage.ForegroundWindow = Layer;
        Tick();
        Assert.Null(_commands.LayerWindowOpen);
    }

    [Fact]
    public void The_watchdog_of_our_dialogs_does_not_count_the_layer_window_as_ours()
    {
        var onScreen = typeof(LayerWindow).GetField("_onScreen", Hidden)!;
        uint us = (uint)Environment.ProcessId;
        Assert.True(JJFlexDialog.IsOurs(77, us));
        onScreen.SetValue(null, (nint)77);
        try
        {
            Assert.False(JJFlexDialog.IsOurs(77, us));
            Assert.True(JJFlexDialog.IsOurs(78, us));
            Assert.False(JJFlexDialog.IsOurs(78, us + 1));
        }
        finally { onScreen.SetValue(null, (nint)0); }
    }
}
