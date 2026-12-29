using System;
using System.Windows.Threading;

namespace JJFlexWpf
{
    /// <summary>
    /// Tells the operator that a choice took effect and could not be saved
    /// (<see cref="AudioOutputConfig.SayChoiceNotSaved"/>), once for a run of saves: a volume
    /// or a level saves at every step of a held key, and the sentence after each step would
    /// talk over the values. Said when the saves have stopped, and only when the last one failed.
    /// </summary>
    /// <remarks>One for each road whose saves replace each other, so that another choice being
    /// saved never takes back a sentence that is still due.</remarks>
    internal sealed class ChoiceNotSavedNotice
    {
        /// <summary>Longer than the repeat of a held key, first repeat included.</summary>
        internal static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(700);

        private readonly TimeSpan _settled;
        private DispatcherTimer? _due;

        internal ChoiceNotSavedNotice(TimeSpan? settled = null) => _settled = settled ?? Settled;

        /// <summary>A save was made; say so later when it failed, and take back an earlier failure when it did not.</summary>
        internal void Note(bool saved)
        {
            _due?.Stop();
            if (saved) return;
            if (Dispatcher.FromThread(System.Threading.Thread.CurrentThread) is not { } dispatcher)
            {
                AudioOutputConfig.SayChoiceNotSaved();
                return;
            }
            _due = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = _settled };
            _due.Tick += (s, e) => { ((DispatcherTimer)s!).Stop(); AudioOutputConfig.SayChoiceNotSaved(); };
            _due.Start();
        }
    }
}
