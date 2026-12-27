#nullable enable
using System;
using System.Threading;

namespace Radios.Speech
{
    /// <summary>
    /// At Chatty, the key the operator pressed is named in front of what it did
    /// (#778). Noel, 2026-10-21: "For all keys, like you get when you press
    /// audio layer or jj key, it should tell you what you pressed."
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One sentence.</b> The key dispatch announces the press with
    /// <see cref="Press"/>, and the next thing <see cref="ScreenReaderOutput"/>
    /// says takes the name in front of it, so the name cannot be cut by the
    /// result nor the result wait for the name. A key that says nothing within
    /// <see cref="AloneAfterMs"/> (it opened a window, or only made a sound) has
    /// its name said alone.
    /// </para>
    /// <para>
    /// <b>A held key is named once.</b> The same name again within
    /// <see cref="HeldMs"/> of the last press is a hold: Windows repeats, or
    /// JAWS's down and up pairs about 250 ms apart. The time is
    /// <see cref="FreshPressGate"/>'s.
    /// </para>
    /// <para>
    /// Transmit safety sentences and alarms never carry a name: they go through
    /// roads that do not ask.
    /// </para>
    /// </remarks>
    public static class PressedKeyName
    {
        internal const int HeldMs = 1100;
        internal const int AloneAfterMs = 600;

        private static readonly object Gate = new();
        private static string? _waiting;
        private static long _press;
        private static string? _last;
        private static long _lastAt;

        /// <summary>True in the running application, set once at start-up. A test turns it on for itself.</summary>
        public static bool InUse { get; set; }

        /// <summary>Test seams: the clock, and "do this after so many milliseconds".</summary>
        internal static Func<long> Clock = () => Environment.TickCount64;
        internal static Action<int, Action> After = Later;

        private static bool Wanted => InUse && AccessibilityConfig.Current.SpeakPressedKeys
            && ScreenReaderOutput.Admits(VerbosityLevel.Chatty);

        /// <summary>
        /// A key was pressed and is about to act. <paramref name="name"/> is
        /// null for a key with no name to say (the JJ key itself, a layer's
        /// door), whose own sentence is what the operator hears.
        /// </summary>
        public static void Press(string? name)
        {
            long press;
            lock (Gate)
            {
                bool held = name != null && name == _last && Clock() - _lastAt <= HeldMs;
                _last = name;
                _lastAt = Clock();
                if (held) return;
                _waiting = Wanted ? name : null;
                press = ++_press;
                if (_waiting == null) return;
            }
            After(AloneAfterMs, () => SayAlone(press));
        }

        /// <summary>The key turned out to be nobody's here, so it is not named: whatever has the focus answers it.</summary>
        public static void NotAPress()
        {
            lock (Gate) { _waiting = null; _last = null; }
        }

        /// <summary><paramref name="message"/> with the waiting key's name in front, once.</summary>
        internal static string Lead(string message)
        {
            string? name;
            lock (Gate) { name = _waiting; _waiting = null; }
            return name == null ? message : Lexicon.Get("leader.pressed_key.lead", ("key", name), ("message", message));
        }

        private static void SayAlone(long press)
        {
            string? name;
            lock (Gate)
            {
                if (press != _press) return;
                name = _waiting;
                _waiting = null;
            }
            if (name != null)
                ScreenReaderOutput.Speak(name, SpeechIntent.Queue, VerbosityLevel.Chatty, subject: SpeechSubject.PressedKey);
        }

        private static void Later(int ms, Action action)
        {
            Timer? timer = null;
            timer = new Timer(_ => { timer?.Dispose(); action(); }, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(ms, Timeout.Infinite);
        }

        /// <summary>Back to how a test process starts: off, nothing waiting, the real clock.</summary>
        public static void ResetForTest()
        {
            lock (Gate) { _waiting = null; _last = null; _lastAt = 0; _press++; }
            InUse = false;
            Clock = () => Environment.TickCount64;
            After = Later;
        }
    }
}
