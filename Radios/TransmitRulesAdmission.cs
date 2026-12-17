#nullable enable
using System.Threading;

namespace Radios
{
    /// <summary>
    /// The operator's Yes, in the Fix tool, to transmitting ONE check past the
    /// transmit rules into a declared dummy load (#1307, ruled by Noel 2026-12-11,
    /// question J3 of 2026-12-07; repair round 5 of junk box batch 31), as it
    /// travels from the check to its one key.
    /// </summary>
    /// <remarks>
    /// <para><b>It reaches the key by hand, never by a field.</b> The check passes it
    /// into <see cref="TransmitKillSwitch"/>'s raise as an argument (not the send's
    /// connection pin, which means something else), and the raise hands it to
    /// <c>FlexBase.EnqueueKeyOn</c> through a thread-static marker set immediately
    /// before its one <c>rig.Transmit = true</c> and cleared in a finally
    /// immediately after, as the antenna tuner's own key is marked. So no other key,
    /// on this thread or another, before or after, can carry it.</para>
    /// <para><b>The rules are still asked at every step, silently.</b> Each ask it
    /// covers consults the judge, records what the judge said here, and refuses
    /// nothing: no refusal is spoken or traced, because the operator has just been
    /// told the reason and answered Yes. The check writes one audit line from what
    /// is recorded here, at its key, saying whether the key happened.</para>
    /// <para>The teardown and callsign asks are never covered: only the transmit
    /// rules.</para>
    /// </remarks>
    internal sealed class TransmitRulesAdmission
    {
        private int _asks;

        internal TransmitRulesAdmission(string what) => What = what ?? "";

        /// <summary>What is keying, for the audit line.</summary>
        internal string What { get; }

        /// <summary>What the judge said when the check's own ask consulted it, or null before.</summary>
        internal TransmitVerdict? AtTheCheck { get; private set; }

        /// <summary>What the judge said at the raise, or null when the raise never got that far.</summary>
        internal TransmitVerdict? AtTheRaise { get; private set; }

        /// <summary>What the judge said at <c>EnqueueKeyOn</c>, the key itself, or null when the key was never asked.</summary>
        internal TransmitVerdict? AtTheKey { get; private set; }

        /// <summary>How many times the judge was consulted under this admission.</summary>
        internal int Asks => Volatile.Read(ref _asks);

        /// <summary>The transmit power setting read at the raise, beside <see cref="AtTheRaise"/>
        /// (#1376); null when the raise never got that far, -1 when it could not be read.</summary>
        internal int? PowerAtTheRaise { get; private set; }

        /// <summary>The transmit power setting read at <c>EnqueueKeyOn</c>, beside
        /// <see cref="AtTheKey"/> (#1376): the setting the key was made with, read before the
        /// wait for the radio to confirm, so a change during that wait is not reported as the
        /// key's. Null when the key was never asked, -1 when it could not be read.</summary>
        internal int? PowerAtTheKey { get; private set; }

        /// <summary>The radio's power scale read with <see cref="PowerAtTheRaise"/>, so the
        /// audit line says that setting in the watts it gave (repair round 8; words only).</summary>
        internal PowerWordsScale ScaleAtTheRaise { get; private set; } = PowerWordsScale.Standard;

        /// <summary>The radio's power scale read with <see cref="PowerAtTheKey"/> (repair round 8; words only).</summary>
        internal PowerWordsScale ScaleAtTheKey { get; private set; } = PowerWordsScale.Standard;

        internal void NoteAtTheCheck(TransmitVerdict v) { AtTheCheck = v; Interlocked.Increment(ref _asks); }

        internal void NoteAtTheRaise(TransmitVerdict v) { AtTheRaise = v; Interlocked.Increment(ref _asks); }

        internal void NoteAtTheKey(TransmitVerdict v) { AtTheKey = v; Interlocked.Increment(ref _asks); }

        /// <summary>The verdict at the raise, the power setting read with it, and the
        /// radio's scale for saying that setting in watts.</summary>
        internal void NoteAtTheRaise(TransmitVerdict v, int powerSettingWatts, PowerWordsScale scale)
        {
            PowerAtTheRaise = powerSettingWatts;
            ScaleAtTheRaise = scale;
            NoteAtTheRaise(v);
        }

        /// <summary>The verdict at the key, the power setting read with it, and the
        /// radio's scale for saying that setting in watts.</summary>
        internal void NoteAtTheKey(TransmitVerdict v, int powerSettingWatts, PowerWordsScale scale)
        {
            PowerAtTheKey = powerSettingWatts;
            ScaleAtTheKey = scale;
            NoteAtTheKey(v);
        }
    }
}
