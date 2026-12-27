using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Radios
{
    /// <summary>What one low-level key event means for the system-wide keys.</summary>
    public enum SystemWideAction
    {
        /// <summary>Nothing of ours.</summary>
        None,

        /// <summary>The system-wide JJ key went down: open the layer and wait for the next key.</summary>
        LeaderArmed,

        /// <summary>Escape while the layer was waiting: close it.</summary>
        LeaderCancelled,

        /// <summary>The key after the JJ key, with its modifiers, in <see cref="SystemWideDecision.Key"/>.</summary>
        LeaderKey,

        /// <summary>First down of the push-to-talk chord: key the transmitter.</summary>
        PttDown,

        /// <summary>The push-to-talk key came up: unkey.</summary>
        PttUp,

        /// <summary>First down of the transmit-lock chord: toggle the lock.</summary>
        LockToggle,
    }

    /// <summary>
    /// The verdict on one key event: whether the program that has the
    /// keyboard gets to see it, and what we do about it.
    /// </summary>
    public readonly struct SystemWideDecision
    {
        public SystemWideDecision(bool swallow, SystemWideAction action, Keys key = Keys.None, bool helpLetGo = false)
        {
            Swallow = swallow;
            Action = action;
            Key = key;
            HelpLetGo = helpLetGo;
        }

        /// <summary>True: the focused program never sees this event.</summary>
        public bool Swallow { get; }

        public SystemWideAction Action { get; }

        /// <summary>For <see cref="SystemWideAction.LeaderKey"/>: the second key with its modifiers.</summary>
        public Keys Key { get; }

        /// <summary>The foreground and bridge observed for this second key, before posting.</summary>
        public bool FromOutside { get; internal init; }
        public SystemWideLayerRequest? Request { get; internal init; }

        /// <summary>
        /// The layer had said "H for the list, Escape to cancel" and the
        /// operator pressed something else: it has let go, and the host should
        /// clear its own help-armed flag. The event itself is NOT swallowed.
        /// </summary>
        public bool HelpLetGo { get; }

        public static readonly SystemWideDecision Pass = new(false, SystemWideAction.None);
        public static readonly SystemWideDecision Eat = new(true, SystemWideAction.None);
    }

    /// <summary>
    /// The pure decision behind the system-wide keyboard hook (#307): given
    /// one low-level key event and what has gone before, say whether to
    /// swallow it and what it means. No Win32, no timers, no radio — so a
    /// test can replay the probe's measured streams against it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The two rules the probe paid for, 2026-10-05.</b> First: a held key
    /// repeats its DOWN every ~30 ms and sends ONE UP, so the first down keys,
    /// every repeat is eaten and ignored, and the up unkeys — anything else
    /// keys and unkeys the radio thirty times a second. Second: <b>a release
    /// is matched by KEY CODE ALONE.</b> The probe's second run logged 110
    /// downs and one up because it matched the release against live modifier
    /// state, and an operator lifts a modifier before the main key. A
    /// push-to-talk built that way keys the radio and never hears the release.
    /// </para>
    /// <para>
    /// <b>Modifier events are never ours.</b> Shift, Ctrl, Alt and the
    /// Windows keys pass through untouched in every state, including while
    /// the layer is waiting for its second key — the operator reaching for
    /// Shift+A must not have the Shift read as the second key.
    /// </para>
    /// <para>
    /// <b>The leader eats both edges of the second key.</b> The probe
    /// swallowed only the DOWN of the digit; its UP would then have landed in
    /// the logger as a stray key-up. Both edges are kept here.
    /// </para>
    /// <para>
    /// <b>Parity with the in-app layer after an unknown key.</b> Inside the
    /// window, "Unknown key. H for the list, Escape to cancel" leaves the
    /// layer armed for exactly those keys (#303). The host tells this class
    /// when that happened (<see cref="SetHelpArmed"/>), and the next key is
    /// then H, the slash key or Escape — ours — or anything else, which lets
    /// go and passes through, exactly as the in-app layer does.
    /// </para>
    /// <para>
    /// <b>Only fresh presses are offered to the bridge last (#749).</b> When the
    /// second key opens a layer over another program, the key presses that
    /// follow are held until that window has the keyboard
    /// (<see cref="SystemWideKeyBridge"/>). Push to talk, the transmit lock
    /// and the JJ key are all decided before it, so they and their releases
    /// are exactly what they are with no bridge.
    /// </para>
    /// <para>
    /// Not thread-safe by itself. The hook callback and the fail-safe poll
    /// both touch it, and the host holds one lock around every call; the
    /// calls are a handful of comparisons, so the lock is never contended for
    /// longer than that.
    /// </para>
    /// </remarks>
    public sealed class SystemWideKeyDecider
    {
        private const uint VK_ESCAPE = 0x1B;
        private const uint VK_H = 0x48;
        private const uint VK_OEM_2 = 0xBF;   // the slash key, Shift or not

        private SystemWideKeySet _set = SystemWideKeySet.Off;

        private bool _pttHeld;
        private bool _lockDown;
        private bool _leaderDown;
        private bool _leaderArmed;
        private bool _helpArmed;
        private Keys _helpArmedChord;
        private Keys _helpArmedSecondChord;
        private uint _secondKeyVk;

        private static readonly IReadOnlySet<Keys> NoDoors = new HashSet<Keys>();
        private readonly SystemWideKeyBridge _bridge = new();
        private IReadOnlySet<Keys> _layerDoors = NoDoors;
        private long _nowMs;
        private bool _anotherProgramInFront;
        private IntPtr _foreground;
        private ShiftSide _shiftSide;

        /// <summary>
        /// The chords in force. Replaceable live; held state survives the
        /// swap. Stored as the hook honours it (<see cref="SystemWideKeySet.AsHonoured"/>),
        /// so a role whose switch is off carries no chord here and every rule
        /// below treats it exactly as an unassigned one.
        /// </summary>
        public SystemWideKeySet Set
        {
            get => _set;
            set
            {
                _set = (value ?? SystemWideKeySet.Off).AsHonoured();
                if (_layerDoors.Count != 0 && _set.Leader == Keys.None)
                {
                    _bridge.Drop();
                    ExpireWaiting();
                    _leaderDown = false;
                    _secondKeyVk = 0;
                }
            }
        }

        /// <summary>
        /// True while the layer is in a BARE waiting state — the JJ key has
        /// been pressed and no second key has come, or the unknown-key answer
        /// has left it waiting for H, the slash key or Escape. Nothing is on
        /// screen in either; this is what the host's timeout guards.
        /// </summary>
        public bool Waiting => _leaderArmed || _helpArmed;

        /// <summary>
        /// The host's clock ran out on a bare waiting state: forget it, so
        /// the next key goes to whatever program has the keyboard. The JJ
        /// key's own held-down state is kept, so its eventual up edge is still
        /// swallowed rather than landing in that program as a stray key-up.
        /// </summary>
        public void ExpireWaiting()
        {
            _leaderArmed = false;
            _helpArmed = false;
        }

        /// <summary>True while a push-to-talk down has been seen and its up has not.</summary>
        public bool PttHeld => _pttHeld;

        /// <summary>True while the layer is waiting for the key after the JJ key.</summary>
        public bool LeaderArmed => _leaderArmed;

        /// <summary>
        /// The in-app layer answered an unknown key and is waiting for H, the
        /// slash key or Escape — so this class must claim exactly those three
        /// next and nothing else.
        /// </summary>
        public void SetHelpArmed(bool armed) => SetHelpArmed(armed, Keys.None);

        /// <summary>
        /// The same, after a near miss (#693): the in-app layer also waits for
        /// the chord the near miss named, so this class claims that chord as
        /// well as H, the slash key and Escape. <see cref="Keys.None"/> after
        /// an unknown key.
        /// </summary>
        public void SetHelpArmed(bool armed, Keys nearMissChord) => SetHelpArmed(armed, nearMissChord, Keys.None);

        /// <summary>
        /// The same, when the near miss named a second chord (#835 fix round:
        /// a bare letter with both a Ctrl and an Alt chord names both), so this
        /// class claims either of them.
        /// </summary>
        public void SetHelpArmed(bool armed, Keys nearMissChord, Keys secondChord)
        {
            _helpArmed = armed;
            _helpArmedChord = armed ? nearMissChord : Keys.None;
            _helpArmedSecondChord = armed ? secondChord : Keys.None;
        }

        /// <summary>
        /// The second keys that open a layer. Only these start the bridge, and
        /// with none given, as until the layer window is wired, nothing does.
        /// </summary>
        public IReadOnlySet<Keys> LayerDoors
        {
            get => _layerDoors;
            set
            {
                _layerDoors = value ?? NoDoors;
                if (_layerDoors.Count == 0) _bridge.Reset();
            }
        }

        /// <summary>
        /// What the bridge needs to know about the event about to be decided:
        /// the hook's time, whether another program is in front (read on a
        /// possible second key), and which Shift is down (read while the
        /// bridge is open). Nothing but the bridge reads these.
        /// </summary>
        public void NoteMoment(long nowMs, bool anotherProgramInFront, ShiftSide shiftSide, IntPtr foreground = default)
        {
            _nowMs = nowMs;
            _foreground = foreground;
            _anotherProgramInFront = anotherProgramInFront;
            _shiftSide = shiftSide;
        }

        /// <summary>True while a new key press would be held for a layer.</summary>
        public bool HoldingAt(long nowMs) => _bridge.IsOpenAt(nowMs);

        /// <summary>
        /// The layer window has the keyboard: the held keys, in order, and the
        /// end of the holding, in one step. Null when it is too late, and the
        /// keys are dropped.
        /// </summary>
        public IReadOnlyList<SystemWideHeldKey>? TakeHeldKeys(SystemWideLayerRequest request, long nowMs) =>
            _bridge.Take(request, nowMs);

        public void DropHeldKeys(SystemWideLayerRequest request)
        {
            if (request == _bridge.Pending) _bridge.Drop();
        }

        public SystemWideLayerRequest? PendingRequest => _bridge.Pending;

        /// <summary>
        /// A window receiving Space after hook loss can finish the same
        /// press. This only consumes a retained Space, never starts a new
        /// press or decides a push-to-talk release.
        /// </summary>
        public bool RetainedSpaceAfterHookLoss(bool down, long nowMs) =>
            down ? _bridge.Repeat((uint)Keys.Space, nowMs, false)?.Swallow == true
                 : _bridge.TakesUp((uint)Keys.Space, nowMs, true);

        // Only synchronous callers with no queued work can take the current
        // buffer without a request. A cancellation leaves no keys to replay.
        internal IReadOnlyList<SystemWideHeldKey>? TakeHeldKeys(long nowMs)
        {
            if (!_cancelled) return _bridge.Take(_bridge.Pending, nowMs);
            _cancelled = false;
            return Array.Empty<SystemWideHeldKey>();
        }

        internal void DropHeldKeys() => _bridge.Drop();
        private bool _cancelled;

        /// <summary>
        /// The fail-safe decided the release was missed and unkeyed without
        /// us: forget the hold, so the next down is a fresh press and a stale
        /// up is nobody's business.
        /// </summary>
        public void ForceReleasePtt() => _pttHeld = false;

        /// <summary>Forget every edge in flight. Used at teardown.</summary>
        public void Reset()
        {
            _pttHeld = false;
            _lockDown = false;
            _leaderDown = false;
            _leaderArmed = false;
            _helpArmed = false;
            _secondKeyVk = 0;
            _bridge.Reset();
            _cancelled = false;
        }

        /// <summary>
        /// One low-level key event. <paramref name="held"/> is what Windows
        /// says about the modifiers at this instant; it is consulted only on a
        /// DOWN, never to recognise a release.
        /// </summary>
        public SystemWideDecision Decide(uint vk, bool isDown, SystemWideModifiers held)
        {
            var set = _set;
            if (SystemWideChord.IsModifierVirtualKey(vk)) return SystemWideDecision.Pass;
            if (!set.Enabled)
            {
                if (!isDown) _bridge.TakesUp(vk, _nowMs, false);
                return SystemWideDecision.Pass;
            }

            if (!isDown) return DecideUp(vk, set);
            if (_layerDoors.Count != 0)
            {
                var repeat = _bridge.Repeat(vk, _nowMs,
                    SystemWideChord.MatchesDown(set.PushToTalk, vk, held) ||
                    SystemWideChord.MatchesDown(set.TransmitLock, vk, held));
                if (repeat.HasValue) return repeat.Value;
            }
            var decision = DecideDown(vk, held, set);
            if (decision.Action == SystemWideAction.LeaderCancelled && _bridge.Pending != null)
            {
                _bridge.Drop();
                _cancelled = true;
            }
            return decision;
        }

        private SystemWideDecision DecideUp(uint vk, SystemWideKeySet set)
        {
            // Releases are matched by key code, whatever the modifiers are
            // doing by now. More than one owner can release on the same event
            // only if two roles share a key code (Space for both Space chords),
            // and then the first owner's action is the one that matters.
            bool swallow = false;
            var action = SystemWideAction.None;

            if (_pttHeld && vk == SystemWideChord.VirtualKeyOf(set.PushToTalk))
            {
                _pttHeld = false;
                action = SystemWideAction.PttUp;
                swallow = true;
            }
            if (_lockDown && vk == SystemWideChord.VirtualKeyOf(set.TransmitLock))
            {
                _lockDown = false;
                swallow = true;
            }
            if (_leaderDown && vk == SystemWideChord.VirtualKeyOf(set.Leader))
            {
                _leaderDown = false;
                swallow = true;
            }
            if (_secondKeyVk != 0 && vk == _secondKeyVk)
            {
                _secondKeyVk = 0;
                swallow = true;
            }
            if (_bridge.TakesUp(vk, _nowMs, set.LeaderEnabled)) swallow = true;

            return swallow ? new SystemWideDecision(true, action) : SystemWideDecision.Pass;
        }

        private SystemWideDecision DecideDown(uint vk, SystemWideModifiers held, SystemWideKeySet set)
        {
            // A held JJ key repeats its own DOWN every ~30 ms. Those repeats
            // are eaten BEFORE the second-key question is asked, or holding
            // Ctrl+Shift+J a beat too long would hand Ctrl+Shift+J to the
            // layer as its second key. Found by the first run of this
            // class's own tests, not by a person.
            if (_leaderDown && vk == SystemWideChord.VirtualKeyOf(set.Leader))
                return SystemWideDecision.Eat;

            // The key after the JJ key. Anything that is not a modifier,
            // including a chord that would otherwise be ours.
            if (_leaderArmed)
            {
                _leaderArmed = false;
                if (vk == VK_ESCAPE)
                    return new SystemWideDecision(true, SystemWideAction.LeaderCancelled);
                return SecondKey(vk, (Keys)vk | held.Flags);
            }

            bool helpLetGo = false;
            if (_helpArmed)
            {
                _helpArmed = false;
                if (vk == VK_ESCAPE)
                    return new SystemWideDecision(true, SystemWideAction.LeaderCancelled);
                Keys chord = (Keys)vk | held.Flags;
                if (vk == VK_H || vk == VK_OEM_2
                    || (_helpArmedChord != Keys.None && chord == _helpArmedChord)
                    || (_helpArmedSecondChord != Keys.None && chord == _helpArmedSecondChord))
                {
                    _helpArmedChord = Keys.None;
                    _helpArmedSecondChord = Keys.None;
                    return SecondKey(vk, chord);
                }
                // The layer has let go. This key is NOT ours — but it might
                // still be one of the chords below, so keep going.
                helpLetGo = true;
            }

            // A repeat of the second key while we are still eating its edges.
            if (_secondKeyVk != 0 && vk == _secondKeyVk)
                return new SystemWideDecision(true, SystemWideAction.None, helpLetGo: helpLetGo);

            // Push to talk: first down keys, repeats are eaten and ignored.
            if (_pttHeld)
            {
                if (vk == SystemWideChord.VirtualKeyOf(set.PushToTalk))
                    return new SystemWideDecision(true, SystemWideAction.None, helpLetGo: helpLetGo);
            }
            else if (SystemWideChord.MatchesDown(set.PushToTalk, vk, held))
            {
                _pttHeld = true;
                return new SystemWideDecision(true, SystemWideAction.PttDown, helpLetGo: helpLetGo);
            }

            // Transmit lock: toggles once per press.
            if (_lockDown)
            {
                if (vk == SystemWideChord.VirtualKeyOf(set.TransmitLock))
                    return new SystemWideDecision(true, SystemWideAction.None, helpLetGo: helpLetGo);
            }
            else if (SystemWideChord.MatchesDown(set.TransmitLock, vk, held))
            {
                _lockDown = true;
                return new SystemWideDecision(true, SystemWideAction.LockToggle, helpLetGo: helpLetGo);
            }

            // The JJ key: arms once per press.
            if (_leaderDown)
            {
                if (vk == SystemWideChord.VirtualKeyOf(set.Leader))
                    return new SystemWideDecision(true, SystemWideAction.None, helpLetGo: helpLetGo);
            }
            else if (SystemWideChord.MatchesDown(set.Leader, vk, held))
            {
                _leaderDown = true;
                _leaderArmed = true;
                return new SystemWideDecision(true, SystemWideAction.LeaderArmed, helpLetGo: helpLetGo);
            }

            // Nothing above wanted it. While a layer window is on its way, it
            // is the layer's (#749).
            if (_layerDoors.Count != 0 && _bridge.TakesDown(vk, (Keys)vk | held.Flags, _shiftSide, _nowMs))
                return new SystemWideDecision(true, SystemWideAction.None, helpLetGo: helpLetGo);

            return helpLetGo
                ? new SystemWideDecision(false, SystemWideAction.None, helpLetGo: true)
                : SystemWideDecision.Pass;
        }

        private SystemWideDecision SecondKey(uint vk, Keys chord)
        {
            _secondKeyVk = vk;
            SystemWideLayerRequest? request = null;
            if (_anotherProgramInFront && _layerDoors.Contains(chord))
            {
                if (_bridge.IsOpenAt(_nowMs)) return SystemWideDecision.Eat;
                _cancelled = false;
                request = _bridge.Open(_foreground, _nowMs);
            }
            return new SystemWideDecision(true, SystemWideAction.LeaderKey, chord)
            {
                FromOutside = _anotherProgramInFront,
                Request = request
            };
        }
    }
}
