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

        /// <summary>
        /// Escape was pressed before the layer had its window: never mind. The
        /// layer does not open, and nothing is said about that.
        /// </summary>
        public bool CalledOff { get; internal set; }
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
    /// <b>Escape is never held.</b> It means never mind, at the moment it is
    /// pressed: the request is over, and the host stops a transmission there
    /// and then. Acted on later, it could stop one begun after it, or miss one
    /// begun before it.
    /// </para>
    /// <para>
    /// <b>Dropped, never given back.</b> When nobody took the keys in time
    /// they are thrown away: typed back late into a contest logger they would
    /// become part of a callsign.
    /// </para>
    /// <para>
    /// <b>A key held here is ours until it really comes up</b>, or until
    /// <see cref="PttHoldSpan.ContinuesWithinMs"/> passes with no event for it,
    /// because an up can be lost (the lock screen, an administrator's window).
    /// Until then its repeats never run into the logger and never become push
    /// to talk or the lock. For a key that can transmit
    /// (<see cref="TransmitKeys"/>) a made-up up is not a real one: JAWS sends
    /// a made-up down and up for every repeat of a held Space (measured
    /// 2026-12-27). Made-up keys are never ignored, only not believed about
    /// that: when JAWS sees the keyboard before us they are the only ones we
    /// get. For any other key a made-up up counts, so quick made-up taps stay
    /// separate presses.
    /// </para>
    /// <para>
    /// <b>So is a key still down when the layer window gives the keyboard
    /// up</b>, with one difference: Windows saw that one go down, so Windows
    /// must see it come up. Its repeats are eaten and its up goes through. An
    /// up eaten here would leave Windows saying that Escape or Space is down
    /// until it is next pressed, and the transmit kill switch and the push to
    /// talk filter both ask Windows exactly that.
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

        private readonly Dictionary<uint, (SystemWideLayerRequest Owner, long LastMs, bool WindowsSawIt)> _down = new();
        internal SystemWideLayerRequest? Pending { get; private set; }

        /// <summary>
        /// The keys that can transmit: Space, which does with Ctrl in our own
        /// windows, and the main keys of the push to talk and lock chords.
        /// </summary>
        internal IReadOnlySet<uint> TransmitKeys { get; set; } = new HashSet<uint> { VK_SPACE };

        public bool IsOpenAt(long nowMs) => Pending != null && nowMs < Pending.DeadlineMs;

        internal SystemWideLayerRequest Open(IntPtr window, long nowMs)
        {
            Drop();
            return Pending = new SystemWideLayerRequest(window, nowMs);
        }

        /// <summary>
        /// Another event of a key already held here: true to eat it, false to
        /// let it on into our window (its layer took the keys, so a held arrow
        /// goes on tuning), null when the key is not ours. Asked before
        /// anything looks at the modifiers. Space is never let on: Windows
        /// never saw its press, so a repeat would reach our window as a new
        /// Ctrl+Space, which keys the radio.
        /// </summary>
        internal bool? Eats(uint vk, bool isDown, bool madeUp, bool transmitChord, long nowMs)
        {
            if (!_down.TryGetValue(vk, out var press)) return null;
            bool space = vk == VK_SPACE;
            bool expired = nowMs - press.LastMs >= PttHoldSpan.ContinuesWithinMs;
            if (!expired && (isDown || (madeUp && TransmitKeys.Contains(vk)))) _down[vk] = press with { LastMs = nowMs };
            else _down.Remove(vk);
            if (expired && isDown) return null;
            if (!isDown && press.WindowsSawIt) return false;
            return space || !press.Owner.Taken || transmitChord;
        }

        /// <summary>Only a new press unclaimed by the global roles gets here.</summary>
        internal bool TakesDown(uint vk, Keys chord, ShiftSide shift, long nowMs)
        {
            if (!IsOpenAt(nowMs)) return false;
            Pending!.Held.Add(new SystemWideHeldKey(chord, shift));
            _down[vk] = (Pending, nowMs, false);
            return true;
        }

        /// <summary>Escape went down while the bridge is open. The key itself is ours until it comes up.</summary>
        internal SystemWideLayerRequest CallOff(uint escape, long nowMs)
        {
            var request = Pending!;
            request.CalledOff = true;
            _down[escape] = (request, nowMs, false);
            Drop();
            return request;
        }

        internal IReadOnlyList<SystemWideHeldKey>? Take(SystemWideLayerRequest request, long nowMs)
        {
            if (request != Pending) return null;
            if (!IsOpenAt(nowMs))
            {
                Drop();
                return null;
            }
            Pending = null;
            request.Taken = true;
            return request.Held;
        }

        /// <summary>
        /// The layer window has lost the keyboard, or is about to give it back.
        /// Repeats of a key held here, or pressed in the window and still down,
        /// are eaten until it comes up, or they would run into the program the
        /// operator is in now.
        /// </summary>
        internal void WindowLostTheKeyboard(SystemWideLayerRequest request, IEnumerable<uint> stillDown, long nowMs)
        {
            request.Taken = false;
            foreach (uint vk in stillDown) _down[vk] = (request, nowMs, true);
        }

        internal void Drop()
        {
            Pending?.Held.Clear();
            Pending = null;
        }

        /// <summary>
        /// Stop capture. A lost hook cannot eat repeats, so the window needs
        /// the retained Space even when the rest of the hook has gone, and a
        /// hook put back must not take a repeat for a new transmit press.
        /// </summary>
        internal void Reset()
        {
            Drop();
            foreach (uint vk in _down.Keys)
                if (!TransmitKeys.Contains(vk)) _down.Remove(vk);
        }
    }
}
