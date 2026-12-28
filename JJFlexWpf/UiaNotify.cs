using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using JJTrace;

namespace JJFlexWpf
{
    /// <summary>
    /// Says what a press did through Windows' own UI Automation notification, so
    /// the screen reader queues it, repeats it and brailles it itself (#1556).
    /// </summary>
    /// <remarks>
    /// On trial with one caller, Return to defaults on Settings' Advanced tab.
    /// Not the live region <see cref="UiaLive"/> raises: a notification carries
    /// its own words. It says nothing back about whether it was heard, so it is
    /// not for safety speech, nor for anything said over another program.
    /// </remarks>
    public static class UiaNotify
    {
        /// <summary>Tests: receives the raise in Windows' place.</summary>
        internal static Action<AutomationPeer, string>? RaiseOverride { get; set; }

        /// <summary>
        /// Tell the screen reader the operator's press on <paramref name="element"/>
        /// is done, in these words. A newer one replaces an older one still waiting.
        /// Never throws.
        /// </summary>
        public static void ActionCompleted(UIElement element, string words)
        {
            try
            {
                var peer = UIElementAutomationPeer.CreatePeerForElement(element);
                if (peer is null)
                {
                    Tracing.TraceLine("UiaNotify: no automation peer, not raised: " + words, TraceLevel.Warning);
                    return;
                }
                if (RaiseOverride != null) { RaiseOverride(peer, words); return; }
                peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
                    AutomationNotificationProcessing.MostRecent, words, "JJFlexible.ActionCompleted");
                Tracing.TraceLine("UiaNotify: raised (listener " +
                    AutomationPeer.ListenerExists(AutomationEvents.Notification) + "): " + words, TraceLevel.Info);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("UiaNotify: raise failed: " + ex.Message, TraceLevel.Warning);
            }
        }
    }
}
