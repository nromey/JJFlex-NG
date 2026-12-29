using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using Radios;

namespace JJFlexWpf
{
    /// <summary>What became of the offer to open NVIDIA's page.</summary>
    internal enum NvidiaPageAnswer { Declined, Opened, NotWhileTransmitting, CouldNotOpen }

    /// <summary>
    /// "May I open NVIDIA's page?" (#768). The operator installs NVIDIA's runtime
    /// himself: JJ Flexible downloads nothing and starts no installer. On a yes
    /// the default browser opens one fixed page of NVIDIA's; Escape and No open
    /// nothing.
    /// </summary>
    internal static class NvidiaPageOffer
    {
        /// <param name="why">Why the engine cannot run, the first thing the question says.</param>
        /// <param name="transmitting">Asked again after the answer: nothing takes the keyboard away from someone transmitting.</param>
        internal delegate NvidiaPageAnswer Offer(string why, Func<bool> transmitting);

        /// <summary>The app's offer, on the UI thread. The test project replaces it before its first test, so no test shows a window or opens a browser.</summary>
        internal static Offer App { get; set; } = (why, transmitting) => After(Ask(why), transmitting, OpenPage);

        /// <summary>What a yes does, apart from the window.</summary>
        internal static NvidiaPageAnswer After(bool yes, Func<bool> transmitting, Action<string> open)
        {
            if (!yes) return NvidiaPageAnswer.Declined;
            if (transmitting()) return NvidiaPageAnswer.NotWhileTransmitting;
            try
            {
                open(NvidiaRuntime.DownloadPage);
                return NvidiaPageAnswer.Opened;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("NvidiaPageOffer: the browser did not open: " + ex.Message);
                return NvidiaPageAnswer.CouldNotOpen;
            }
        }

        private static void OpenPage(string page) => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();

        /// <summary>The question. Yes is not the default, Enter on the text does nothing, and Escape is a no.</summary>
        internal static Dialogs.ConfirmActionDialog Question(string why) => new(
            Lexicon.Get("audio.noise_offer.nvidia.title"), why, question: Lexicon.Get("audio.noise_offer.nvidia.question"));

        private static bool Ask(string why)
        {
            var dialog = Question(why);
            var windows = Application.Current?.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
            dialog.Owner = windows?.FirstOrDefault(w => w.IsActive) ?? (Application.Current?.MainWindow is { IsVisible: true } main ? main : null);
            return dialog.ShowDialog() == true;
        }
    }
}
