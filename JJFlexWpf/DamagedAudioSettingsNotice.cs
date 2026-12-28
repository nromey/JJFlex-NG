using System;
using System.Diagnostics;
using Radios;
using Radios.Speech;

namespace JJFlexWpf
{
    /// <summary>
    /// Tells the operator, once, at start, that the saved audio settings file was
    /// damaged and what is in use instead (#1445; ruled by Noel 2026-12-28, J35).
    /// </summary>
    /// <remarks>
    /// <para><b>Where it is called from.</b> With the notice about running
    /// instrumentation, behind Home's arrival, which is the first moment after start
    /// that a sentence survives (<c>MainWindow.NoteRunningInstrumentation</c>). It goes
    /// through the same briefing: with a connect in flight it is a clause of the
    /// composed statement, otherwise it is said there and then.</para>
    /// <para><b>Once for one damaged file.</b> The damaged file is kept beside a good
    /// new one before this speaks, so the next start finds nothing to tell. A file that
    /// was only locked is never told of: it is read again later.</para>
    /// </remarks>
    public static class DamagedAudioSettingsNotice
    {
        /// <summary>Say it if there is something to say. Never throws.</summary>
        public static void SayIfDue() => SayIfDue(RadioConfig.AppDataRoot);

        internal static void SayIfDue(string? rootDir)
        {
            try
            {
                if (AudioOutputConfig.TakeDamagedFileToTell(rootDir) is not bool olderCopy) return;
                string sentence = Lexicon.Get(olderCopy
                    ? "connect.startup.audio_settings_damaged_older_copy"
                    : "connect.startup.audio_settings_damaged_defaults");
                // Critical because the operator did not ask and cannot see it.
                ConnectBriefing.Current.Note(new ConnectFact(ConnectFactKind.DamagedSettingsFile,
                    sentence, sentence, VerbosityLevel.Critical, SpeechSubject.DamagedAudioSettings));
            }
            catch (Exception ex)
            {
                Trace.WriteLine("DamagedAudioSettingsNotice: " + ex.Message);
            }
        }
    }
}
