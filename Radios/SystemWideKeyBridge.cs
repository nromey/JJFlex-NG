using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Radios
{
    /// <summary>
    /// One key press held back for a layer: the chord as it was pressed, and
    /// which Shift was down with it. The side travels with the key because the
    /// filter layer asks which edge is meant, and the finger may be up again
    /// by the time the layer gets the key.
    /// </summary>
    public readonly record struct SystemWideHeldKey(Keys Key, ShiftSide Shift);

    /// <summary>
    /// One outside door press. The queued callback keeps this object, so even
    /// two presses over the same window in one clock tick have distinct owners.
    /// </summary>
    public sealed class SystemWideLayerRequest
    {
        internal SystemWideLayerRequest(IntPtr window, long nowMs)
        {
            ReturnWindow = window;
            DeadlineMs = nowMs + SystemWideKeyBridge.BridgeMs;
        }

        public IntPtr ReturnWindow { get; }
        public long DeadlineMs { get; }
        internal readonly List<SystemWideHeldKey> Held = new();
        internal bool Taken;
    }

    /// <summary>
    /// The bridge (#749): from the moment a layer's door key is pressed in
    /// another program until our layer window has the keyboard, the key
    /// presses that follow are held back from that program and then handed to
    /// the layer in order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measured by the foreground probe of 2026-12-27: the window usually has
    /// the keyboard in 20 to 35 ms, and without this, letters typed with no
    /// gap leaked into the other program in three of four runs.
    /// </para>
    /// <para>
    /// <b>Half a second, hard.</b> The keyboard hook asks with its own time on
    /// every press, so the holding ends even if our window thread is stuck.
    /// </para>
    /// <para>
    /// <b>Dropped, never given back.</b> When nobody took the keys in time
    /// they are thrown away: typed back late into a contest logger they would
    /// become part of a callsign. A key still down at that moment stays ours
    /// until it comes up, or its repeats would run into the logger.
    /// </para>
    /// <para>
    /// Pure and not thread-safe: <see cref="SystemWideKeyDecider"/> owns it,
    /// and the host's one lock is around both.
    /// </para>
    /// </remarks>
    public sealed class SystemWideKeyBridge
    {
        /// <summary>The longest the bridge ever holds a new key press.</summary>
        public const int BridgeMs = 500;

        private const uint VK_SPACE = 0x20;

        // A null owner means the first down went through. A request owns
        // its presses through their ups, even after another request opens.
        private readonly Dictionary<uint, SystemWideLayerRequest?> _down = new();
        internal SystemWideLayerRequest? Pending { get; private set; }

        public bool IsOpenAt(long nowMs) => Pending != null && nowMs < Pending.DeadlineMs;

        internal SystemWideLayerRequest Open(IntPtr window, long nowMs)
        {
            Drop();
            return Pending = new SystemWideLayerRequest(window, nowMs);
        }

        // Classify repeats before looking at today's modifiers. After handoff
        // an arrow may repeat into the window, but adding modifiers must never
        // turn that press into a fresh system-wide command.
        internal SystemWideDecision? Repeat(uint vk, long nowMs, bool transmitChord)
        {
            if (!_down.TryGetValue(vk, out var owner)) return null;
            if (owner == null) return SystemWideDecision.Pass;
            if (vk == VK_SPACE)
            {
                if (_spaceUpMs is long up)
                {
                    if (nowMs - up >= PttHoldSpan.ContinuesWithinMs)
                    {
                        _down.Remove(vk);
                        return null;
                    }
                    SpaceDown(nowMs);
                }
                else _spaceRepeated = true;
            }
            return owner.Taken && vk != VK_SPACE && !transmitChord
                ? SystemWideDecision.Pass : SystemWideDecision.Eat;
        }

        /// <summary>Only a new press unclaimed by the global roles gets here.</summary>
        internal bool TakesDown(uint vk, Keys chord, ShiftSide shift, long nowMs)
        {
            var owner = IsOpenAt(nowMs) ? Pending : null;
            _down[vk] = owner;
            if (owner == null) return false;
            owner.Held.Add(new SystemWideHeldKey(chord, shift));
            if (vk == VK_SPACE) SpaceDown(nowMs);
            return true;
        }

        // A reader may send a very short down/up pair for each repeat. Keep
        // the same gap as the transmit hold span. A continuous stream of
        // downs before the up is an ordinary keyboard hold.
        private long _spaceDownMs;
        private long? _spaceUpMs;
        private bool _spaceRepeated;

        private void SpaceDown(long nowMs)
        {
            _spaceDownMs = nowMs;
            _spaceUpMs = null;
            _spaceRepeated = false;
        }

        internal bool TakesUp(uint vk, long nowMs, bool enabled)
        {
            if (!_down.TryGetValue(vk, out var owner)) return false;
            if (enabled && vk == VK_SPACE && owner != null && !_spaceRepeated &&
                nowMs - _spaceDownMs < PttHoldFilter.ImplausibleReleaseMs)
            {
                _spaceUpMs = nowMs;
                return true;
            }
            _down.Remove(vk);
            return owner != null && (!owner.Taken || vk == VK_SPACE);
        }

        internal IReadOnlyList<SystemWideHeldKey>? Take(SystemWideLayerRequest? request, long nowMs)
        {
            if (request == null || request != Pending) return null;
            if (!IsOpenAt(nowMs))
            {
                Drop();
                return null;
            }
            Pending = null;
            request.Taken = true;
            return request.Held;
        }

        internal void Drop()
        {
            Pending?.Held.Clear();
            Pending = null;
        }

        /// <summary>
        /// Stop capture. A lost hook cannot eat repeats, so the window needs
        /// the retained Space even when the rest of the hook has gone.
        /// </summary>
        internal void Reset()
        {
            Drop();
            _down.TryGetValue(VK_SPACE, out var space);
            _down.Clear();
            if (space != null) _down.Add(VK_SPACE, space);
        }
    }
}
