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

        private readonly List<SystemWideHeldKey> _held = new();
        private readonly HashSet<uint> _down = new();   // held back, and not up yet
        private bool _open;
        private long _openedMs;

        /// <summary>True while a new key press would be held.</summary>
        public bool IsOpenAt(long nowMs) => _open && nowMs - _openedMs < BridgeMs;

        /// <summary>A layer's door key was pressed in another program. A second door starts a fresh bridge.</summary>
        public void Open(long nowMs)
        {
            _held.Clear();
            _open = true;
            _openedMs = nowMs;
        }

        /// <summary>
        /// A key press nothing else claimed. True when it is ours: a new press
        /// held for the layer, or a repeat of one that was. Repeats are not
        /// kept; the key goes on repeating into our window.
        /// </summary>
        public bool TakesDown(uint vk, Keys chord, ShiftSide shift, long nowMs)
        {
            if (_down.Contains(vk)) return true;
            if (!IsOpenAt(nowMs)) return false;
            _down.Add(vk);
            _held.Add(new SystemWideHeldKey(chord, shift));
            return true;
        }

        /// <summary>A key came up. True when its press was held back, so its release is ours too.</summary>
        public bool TakesUp(uint vk) => _down.Remove(vk);

        /// <summary>
        /// The layer window has the keyboard: hand over the held keys, in
        /// order, and stop holding, in one step. Null when it is too late,
        /// which is a failure: the keys are dropped.
        /// </summary>
        /// <remarks>
        /// A key still down is let go here, so its repeats and its release
        /// reach our window and a held arrow goes on tuning. <b>Except Space</b>:
        /// Windows never saw the held press, so the first repeat would reach
        /// the window as a new Ctrl+Space and key the radio. Nothing held here
        /// may do that, so a held Space stays ours until it comes up.
        /// </remarks>
        public IReadOnlyList<SystemWideHeldKey>? Take(long nowMs)
        {
            if (!IsOpenAt(nowMs))
            {
                Drop();
                return null;
            }
            var keys = _held.ToArray();
            Drop();
            _down.RemoveWhere(vk => vk != VK_SPACE);
            return keys;
        }

        /// <summary>It did not work: throw the held keys away and hold no new one.</summary>
        public void Drop()
        {
            _open = false;
            _held.Clear();
        }

        /// <summary>Forget everything. The hook is going away.</summary>
        public void Reset()
        {
            Drop();
            _down.Clear();
        }
    }
}
