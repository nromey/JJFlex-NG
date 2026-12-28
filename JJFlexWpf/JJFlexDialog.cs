using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace JJFlexWpf
{
    /// <summary>
    /// Base class for all JJFlexRadio WPF dialogs.
    /// Provides standard behavior: ESC to close, focus management,
    /// accessibility defaults, and consistent styling.
    /// </summary>
    public class JJFlexDialog : Window
    {
        /// <summary>
        /// Callback invoked after a dialog closes to announce focus-return context.
        /// Set by MainWindow to speak compact status (e.g., "Slice A, 14.175, USB").
        /// </summary>
        public static Action? FocusReturnCallback { get; set; }

        /// <summary>
        /// Where every dialog gets its owner window. Installed once by the host
        /// at startup (the WinForms shell, in ApplicationEvents) and asked by
        /// each dialog as it is constructed; returns <c>0</c> while the shell
        /// has no window handle yet, and the dialog is then simply unowned.
        ///
        /// <para><b>This replaced a guess.</b> Until Sprint 45 Track A the
        /// constructor used <c>Process.MainWindowHandle</c>, which means "the
        /// first visible, unowned top-level window of the process". On the menu
        /// route that happened to be the shell. On the launch route the shell
        /// is not yet visible, and the front door now constructs the radio
        /// picker while "Searching for radios" is still on screen - so the
        /// heuristic would have returned the searching window, and Windows
        /// destroys owned windows with their owner: closing the searching
        /// window would have taken the picker down with it. Who owns a dialog
        /// is a decision the host makes, not a property the dialog infers from
        /// whatever happens to be visible.</para>
        /// </summary>
        public static Func<nint>? OwnerHandleProvider { get; set; }

        /// <summary>
        /// Who owns the title currently pending under
        /// <see cref="Radios.Speech.SpeechSubject.DialogArrival"/> — the
        /// identity the close hook checks before withdrawing anything. The
        /// rule itself lives in <see cref="Radios.Speech.ArrivalTitleClaim"/>
        /// so the search-to-picker handoff order is tested without a window.
        ///
        /// <para>Static because the subject is global: only one window's title
        /// can be the pending one, and which window that is has to be a fact
        /// the OTHER window can read. UI thread only (Loaded and Closed both
        /// run there), so it needs no synchronisation.</para>
        /// </summary>
        private static readonly Radios.Speech.ArrivalTitleClaim ArrivalTitle = new();

        private static nint ResolveOwnerHandle()
        {
            var provider = OwnerHandleProvider;
            if (provider != null)
            {
                try { return provider(); }
                catch { return nint.Zero; }
            }

            // No host installed a provider - the test harnesses realise dialogs
            // without one. The old heuristic is kept for exactly that case, so
            // their behaviour is unchanged.
            try { return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; }
            catch { return nint.Zero; }
        }

        /// <summary>
        /// Once per process, before the first dialog: a Cancel or default
        /// button no longer hands a screen reader the Escape or carriage
        /// return character as its access key (<see cref="DefaultButtonAccessKey"/>).
        /// </summary>
        static JJFlexDialog() => DefaultButtonAccessKey.Install();

        public JJFlexDialog()
        {
            // Load shared dialog styles
            var styles = new ResourceDictionary();
            styles.Source = new Uri("pack://application:,,,/JJFlexWpf;component/Styles/DialogStyles.xaml");
            Resources.MergedDictionaries.Add(styles);

            // Center on parent window
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            // Standard dialog chrome
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            // Tab wraps at both ends. WPF's default (Continue) stops dead at
            // the edges of the tab order, so Shift+Tab from the first control
            // went nowhere and content late in the order was effectively
            // unreachable backward — found at the keyboard 2026-08-10 in the
            // radio selector, but inherited by every dialog built on this
            // base. A dialog is a cycle, not a corridor.
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

            // Owned by the shell, for modality and centering. MainWindow is a
            // UserControl hosted in an ElementHost, so Application.Current.
            // MainWindow is null and WPF cannot find the owner itself; the host
            // says who it is through OwnerHandleProvider (see its remarks for
            // why this is no longer inferred from the process's window list).
            try
            {
                nint owner = ResolveOwnerHandle();
                if (owner != nint.Zero)
                    new WindowInteropHelper(this).Owner = owner;
            }
            catch { /* non-critical — dialog still works, just without modality lock */ }

            // Wire up standard events
            PreviewKeyDown += JJFlexDialog_PreviewKeyDown;
            Loaded += JJFlexDialog_Loaded;
            // Every Cancel and default button in this dialog, from the
            // dialog's own Loaded: the class handler alone is never reached
            // (see DefaultButtonAccessKey's remarks).
            DefaultButtonAccessKey.WatchTree(this);

            // The stranded-focus sentinel runs for the LIFE of the dialog,
            // not just its edges — see StartStrandedFocusSentinel.
            Loaded += (_, _) => StartStrandedFocusSentinel();
            Closed += (_, _) => StopStrandedFocusSentinel();

            // A rising pair when any dialog opens and a falling pair when it
            // closes (#821, Noel 2026-10-25: "it's hard to tell when that's
            // closed since there's the child window"). Here, once, so every
            // dialog has it and none can forget it. Behind its own switch as
            // well as the Dialogs and panels family: "it could get kinda noisy".
            Loaded += (_, _) => { if (PlaysOpenCloseTones) EarconPlayer.DialogOpenTone(); };
            Closed += (_, _) => { if (PlaysOpenCloseTones) EarconPlayer.DialogCloseTone(); };

            // This window's own title is worthless once the window has gone,
            // and until 2026-09-23 nothing said so: a title queued behind a
            // backlog could still be spoken after the dialog it names had been
            // replaced. Supersession reaches the delivery queue now, so an
            // unsent copy is taken back rather than merely made unrescuable
            // (#606).
            //
            // **Scoped to the window that actually owns the pending title, and
            // that is a required correction rather than a tightening (#551).**
            // DialogArrival is one global subject, so the close hook withdrew
            // whatever title was pending — including a SUCCESSOR's.
            // WindowHandoff.CloseAfterSuccessorShown exists precisely to
            // overlap two dialogs: the outgoing search window is closed only
            // AFTER the picker has rendered, and the picker queues its own
            // title from Loaded first. The outgoing window's Closed then fired
            // second and could take the picker's title back before it was ever
            // said — deleting a title the operator needs, in the name of
            // removing one they did not. A fix aimed at a duplicate had become
            // a way to lose the real thing.
            //
            // The rule itself — who may withdraw, and when — lives in
            // Radios.Speech.ArrivalTitleClaim, where a test drives the
            // search-to-picker order without a window. It is a plain claim
            // rather than a ticket because the arbiter's tickets are internal
            // to Radios and this is UI-thread-only code: Loaded and Closed both
            // run on it, so no lock is involved.
            Closed += (_, _) =>
            {
                if (!ArrivalTitle.Release(this)) return;
                Radios.ScreenReaderOutput.Supersede(
                    Radios.Speech.SpeechSubject.DialogArrival, "the dialog closed");
            };
        }

        /// <summary>
        /// ESC closes the dialog with DialogResult = false, unless a number is
        /// half typed in the value field with the keyboard: that Escape cancels
        /// the number, and the next one closes (#1574).
        /// Subclasses can override for custom key handling but should call base.
        /// </summary>
        private void JJFlexDialog_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !Controls.ValueFieldControl.EscapeIsForANumber(e))
            {
                CloseWithResult(false);
                e.Handled = true;
            }
        }

        /// <summary>
        /// Close the dialog, recording <paramref name="result"/> when the window
        /// is modal and simply closing when it is not. Use this instead of
        /// assigning <see cref="Window.DialogResult"/> directly.
        ///
        /// <para><b>Why it exists (#159).</b> WPF's DialogResult setter throws
        /// InvalidOperationException on any window that was not opened with
        /// ShowDialog(). A dialog cannot know how it was opened: ConnectingDialog
        /// is legitimately shown non-modally, and the Tier 1 accessibility suite
        /// realises every dialog with Show(). Several dialogs assigned
        /// DialogResult from their Loaded handler as an early exit — a WinForms
        /// idiom ported literally — and on 2026-08-20 and again on 2026-08-21
        /// the resulting throw during window realisation aborted the whole
        /// suite, the second time leaving Export Log and ATU Memories windows
        /// stranded on the operator's screen mid-session. The try/catch is the
        /// same guard the Escape handler above has carried since
        /// ConnectingDialog went non-modal; this puts it in one named place.</para>
        /// </summary>
        protected void CloseWithResult(bool result)
        {
            try { DialogResult = result; } catch (InvalidOperationException) { }
            Close();
        }

        /// <summary>
        /// On load: sync AutomationProperties.Name with Title,
        /// then focus the first interactive control.
        /// </summary>
        private void JJFlexDialog_Loaded(object sender, RoutedEventArgs e)
        {
            // Set automation name from title for screen readers
            // A dialog announcing itself is real speech arriving, which is
            // exactly what a progress voice exists to stand in for until it
            // does. Stop it HERE — at the announcement — rather than anywhere
            // earlier.
            //
            // It was in DiscoveringRadiosWindow's constructor for a few hours
            // on 2026-08-25 and that was wrong in the way that matters: the
            // window is CONSTRUCTED, then discovery runs for five and a half
            // seconds on the same thread, and only THEN is it shown. Measured
            // that morning — constructed at 1295 ms, spoke at 6899 ms. So the
            // voice fell silent one second in and the operator got the entire
            // wait in silence anyway, with zero repeats. Noel heard exactly
            // that: one line, then nothing.
            //
            // Here it also covers every other dialog for free, which is right:
            // whatever a progress voice was covering, a dialog opening has
            // superseded it.
            Radios.ProgressVoice.Stop("dialog announced: " + (Title ?? "(untitled)"));

            if (!string.IsNullOrEmpty(Title))
            {
                AutomationProperties.SetName(this, Title);

                // Speak the title explicitly - NVDA may read the focused control
                // instead of the window title.
                //
                // QUEUED, not interrupting. This one line is inherited by 74
                // dialogs, so as an interrupt it meant that opening ANY dialog
                // anywhere destroyed whatever was being spoken at that instant.
                // Confirmed victims included "The radio disconnected", the
                // update-check error, "Opening SmartLink login" and the connect
                // sequence itself - which is why a successful connect emitted
                // eight utterances and the operator heard about two.
                //
                // A dialog opening is the START of a series, never a supersession
                // of one. Surveyed and re-bucketed 2026-08-18.
                //
                // **It carries a subject now, and cannot outlive its own
                // window (#606, #551).** Noel's transcript of 2026-09-23 has
                // the search title arriving a third time at the moment that
                // window was about to be replaced by the picker. A title still
                // queued when its dialog closes is taken back by the
                // supersede below rather than spoken over whatever replaced
                // it, and a newer dialog's title retires an unheard older one,
                // because only one window is in front of the operator at a
                // time.
                //
                // **The line itself STAYS, and that is a decision rather than
                // an omission.** Astra is right that this is a third producer
                // of the window's name, beside the progress voice and NVDA's
                // own narration of the native window, and that the
                // architectural answer is for the focused accessibility
                // surface to own window identity alone. But nothing here can
                // know what the reader said — there is no channel that reports
                // native narration — so the announcement cannot be made
                // conditional on it, and taking it out for all 74 dialogs
                // needs each affected arrival checked at the keyboard for a
                // real named focus destination first. A dialog that announces
                // nothing is worse than one that announces twice. Note also
                // what the transcript actually shows: in that run OUR copy was
                // withdrawn before it reached NVDA and the duplicate he heard
                // was the reader's own, so removing this line would not have
                // changed that launch.
                //
                // **A dialog that has been checked at the keyboard can opt
                // out, one at a time (SpeaksOwnTitle).** That is the
                // per-window check the paragraph above asks for, done.
                if (SpeaksOwnTitle)
                {
                    Radios.ScreenReaderOutput.Speak(
                        Title, Radios.Speech.SpeechIntent.Queue, Radios.VerbosityLevel.Terse,
                        subject: Radios.Speech.SpeechSubject.DialogArrival);

                    // We are now the window whose title is pending. Claiming it
                    // here — after the announcement, on the UI thread — is what
                    // stops an outgoing dialog's Closed hook withdrawing it during
                    // a deliberate handoff; see the constructor.
                    ArrivalTitle.Claim(this);
                }
            }

            // Focus first interactive control
            FocusFirstControl();
        }

        /// <summary>
        /// Take the foreground once the window is actually on screen.
        ///
        /// **Not at Loaded.** Loaded fires while ShowDialog is still bringing
        /// the window up, before it is visible, and SetForegroundWindow on a
        /// window that is not yet shown fails silently - which is exactly the
        /// silent refusal this exists to defeat. Reported 2026-08-18: the
        /// discovering window took focus correctly, the picker opening behind
        /// it did not, and the operator had to Alt-Tab to find it.
        ///
        /// The window-to-window transition is the hard case. When one of our
        /// windows closes and the next opens there is a moment with nothing of
        /// ours on screen, so the foreground escapes to whatever was behind us.
        /// ContentRendered runs after that has settled and after we are
        /// visible, which is the first point SetForegroundWindow can succeed.
        ///
        /// Activate() as well: the grab makes us the foreground WINDOW, and
        /// Activate makes WPF treat us as the active one - which is what makes
        /// keyboard focus inside the dialog stick rather than being restored to
        /// whatever WPF last remembered.
        /// </summary>
        protected override void OnContentRendered(System.EventArgs e)
        {
            base.OnContentRendered(e);

            Radios.WindowActivation.EnsureForeground(
                new System.Windows.Interop.WindowInteropHelper(this).Handle);
            try { Activate(); } catch { }

            // Focus again now that we are genuinely active. The pass in Loaded
            // set logical focus on a window Windows had not activated yet, so
            // keyboard focus never landed - and on Alt-Tab the operator arrived
            // on whatever WPF fell back to, which in the reported case was the
            // network identity card at the BOTTOM of the dialog.
            FocusFirstControl();

            // Bank the sentinel's baseline now, not two seconds from now.
            // The #529 reclaim rule only fires for a foreground that was
            // verifiably ours earlier in this dialog's life; a theft in the
            // first interval would otherwise look like "never had it".
            StrandedFocusTick();
        }

        /// <summary>
        /// On close: schedule deferred focus-return context announcement.
        /// Uses ApplicationIdle priority so it fires after focus settles back to main window.
        /// </summary>
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);

            // Deferred context announcement — fires after focus returns to main window
            if (FocusReturnCallback != null)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, FocusReturnCallback);
                ReturnLandingPosted = true;
            }
        }

        /// <summary>
        /// True once this dialog's close has posted the return-to-app landing
        /// (<see cref="FocusReturnCallback"/>). The evidence a caller needs that
        /// the window really was shown and closed: <see cref="ShowModalDialog"/>
        /// returns false both for an ordinary Close or Escape and for a show
        /// that failed, so its result cannot tell them apart.
        /// </summary>
        internal bool ReturnLandingPosted { get; private set; }

        /// <summary>
        /// Whether this dialog speaks its own title on arrival, beside the
        /// screen reader's narration of the window. True for every dialog
        /// until one is checked at the keyboard and found to be announced
        /// by the reader alone; that dialog overrides it to false, and the
        /// operator then hears the name once instead of twice.
        /// </summary>
        protected internal virtual bool SpeaksOwnTitle => true;

        /// <summary>
        /// Whether this dialog plays the open and close tones (#821). True for
        /// every dialog except the ones that come and go on their own during a
        /// connect, which override it to false: the bench of 2026-10-25 heard
        /// "two opens and a close before it even connected", and Noel ruled
        /// "I'd silence the radio list and the searching list".
        /// </summary>
        protected internal virtual bool PlaysOpenCloseTones => true;

        /// <summary>
        /// Finds and focuses the first focusable interactive control in the dialog.
        /// Skips labels, group boxes, and other non-interactive elements.
        /// </summary>
        protected virtual void FocusFirstControl()
        {
            // MoveFocus will find the first focusable element in tab order
            MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        // ── Stranded-focus sentinel (#395 follow-on, 2026-08-30) ─────────
        //
        // Every repair this base class had fires at an EDGE — activation at
        // ContentRendered, the focus-return landing at close. A dialog left
        // OPEN and unattended has no edge, and on 2026-08-30 the operator hit
        // exactly that three times: the foreground escaped while Settings
        // (once) or the radio picker (twice) sat open, keys reached nothing,
        // the screen reader fell silent, and nothing in the application ever
        // looked again. One session recovered only when he stumbled into an
        // OS-level escape about 195 seconds later; the others only when the
        // connect scope's failsafe happened to run its landing at 120.
        //
        // So: while a dialog is open, look every couple of seconds. The
        // DECISION lives in Radios.StrandedFocusSentinel, pure and pinned by
        // Radios.Tests — most importantly the rule that a FOREIGN foreground
        // is never repaired over ON ITS OWN: an operator reading email while
        // the picker waits is a choice, and stealing the foreground back on
        // a timer would be worse than the outage. The two provable black
        // holes are repaired — no foreground window anywhere, or a foreground
        // of our own process whose thread has no focus window — and the
        // repair is to reactivate THIS dialog, the thing the operator left
        // open.
        //
        // Sprint 44 Track Q (#529) added the one foreign case that is NOT a
        // choice. On 2026-09-02 the Select Radio dialog sat open, idle, and
        // the foreground went to another process with no keystroke and no
        // click from the operator — Windows lets any process take it once
        // the foreground has been idle past the lock timeout — and this
        // sentinel watched it happen for the whole outage and, correctly
        // under its own rule, did nothing. The sample now carries the OS's
        // last-input time, and only a foreign foreground that arrived while
        // the operator was idle, over a MODAL of ours, from a window that is
        // not a security prompt, is taken back — and taken back with an
        // explanation spoken a beat later, because a silent recovery leaves
        // a blind operator with an unexplained outage and an unexplained
        // outage reads as a crash. That is the whole difference between this
        // and the 2026-08-30 stranded-keyboard class: same tick, same
        // debounce, one more piece of evidence.
        //
        // Per-instance on purpose: dialogs live on more than one thread (the
        // Connecting window pumps its own), so a shared static timer would
        // race. A dialog whose owner chain disabled it (a modal child is up)
        // stands down and lets the child's own sentinel do the looking.

        private System.Windows.Threading.DispatcherTimer? _strandedFocusTimer;
        private readonly Radios.StrandedFocusSentinel _strandedFocus = new();

        private void StartStrandedFocusSentinel()
        {
            if (_strandedFocusTimer != null)
            {
                _strandedFocusTimer.Start();
                return;
            }
            _strandedFocusTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = System.TimeSpan.FromMilliseconds(
                    Radios.StrandedFocusSentinel.CheckIntervalMs)
            };
            _strandedFocusTimer.Tick += (_, _) => StrandedFocusTick();
            _strandedFocusTimer.Start();
        }

        private void StopStrandedFocusSentinel()
        {
            _strandedFocusTimer?.Stop();
        }

        private void StrandedFocusTick()
        {
            try
            {
                if (!IsVisible) return;

                var own = new WindowInteropHelper(this).Handle;
                if (own == nint.Zero) return;

                // A modal child has this dialog Win32-disabled: the child owns
                // the operator, and its own sentinel is the one on watch.
                if (!NativeFocusProbe.IsWindowEnabled(own)) return;

                var fg = NativeFocusProbe.GetForegroundWindow();
                var sample = SampleDesktop(fg);

                // The operator's off switch, applied to the verdict rather
                // than folded into it: the sentinel reaches the same
                // conclusion from the same evidence at either setting, and
                // only the ACT is withheld. That is what lets the disabled
                // trace below be worth reading.
                bool reclaimEnabled =
                    Radios.AccessibilityConfig.Current.ReclaimStolenForeground;

                switch (Radios.StrandedFocusSentinel.WithOperatorPreference(
                            _strandedFocus.Decide(sample), reclaimEnabled))
                {
                    case Radios.StrandedFocusSentinel.Verdict.ReactivateOverBlackHole:
                        JJTrace.Tracing.TraceLine(
                            $"JJFlexDialog: keyboard focus is stranded (no window taking input) "
                            + $"while '{Title}' sits open - reactivating it (sentinel)",
                            System.Diagnostics.TraceLevel.Warning);
                        Reactivate(own);
                        break;

                    case Radios.StrandedFocusSentinel.Verdict.ReclaimFromForeignThief:
                        ReclaimFromThief(own, fg, sample);
                        break;

                    case Radios.StrandedFocusSentinel.Verdict.ReclaimSuppressedByPreference:
                        ReportSuppressedReclaim(fg, sample);
                        break;

                    case Radios.StrandedFocusSentinel.Verdict.StandDownThiefPersists:
                        {
                            var thief = Radios.DesktopWindowCensus.Describe(fg);
                            // When the watchdog is switched off nothing was
                            // ever reclaimed, so the same line would otherwise
                            // read as a fight that never happened. Say which
                            // it was.
                            string tail = reclaimEnabled
                                ? "standing down until they do"
                                : "this is where it would have given up - the watchdog is "
                                  + "switched off, so nothing was ever taken back";
                            JJTrace.Tracing.TraceLine(
                                $"JJFlexDialog: '{thief.ProcessName}' (class {thief.ClassName}, "
                                + $"'{thief.Title}') keeps taking the foreground from '{Title}' and "
                                + $"the operator has not touched anything since the last reclaim - "
                                + $"{tail} (watchdog, "
                                + $"cap {Radios.StrandedFocusSentinel.MaxReclaimsPerIdleStretch})",
                                System.Diagnostics.TraceLevel.Warning);
                        }
                        break;
                }
            }
            catch (System.Exception ex)
            {
                JJTrace.Tracing.TraceLine(
                    $"JJFlexDialog: stranded-focus sentinel tick failed: {ex.Message}",
                    System.Diagnostics.TraceLevel.Warning);
            }
        }

        private void Reactivate(nint own)
        {
            Radios.WindowActivation.EnsureForeground(own);
            try { Activate(); } catch { /* best effort */ }
            if (!IsKeyboardFocusWithin) FocusFirstControl();
        }

        /// <summary>
        /// The #529 repair: take the foreground back from another process
        /// that took it from an idle operator, record who it was, and
        /// explain — after the reader has announced the window it landed on.
        /// </summary>
        private void ReclaimFromThief(nint own, nint fg, in Radios.StrandedFocusSentinel.Sample sample)
        {
            var thief = Radios.DesktopWindowCensus.Describe(fg);
            long idleMs = sample.NowMs - sample.LastInputMs;
            long heldAgoMs = sample.NowMs - _strandedFocus.LastOursMs;
            JJTrace.Tracing.TraceLine(
                $"JJFlexDialog: the foreground was TAKEN from '{Title}' by pid {thief.ProcessId} "
                + $"'{thief.ProcessName}' (class {thief.ClassName}, title '{thief.Title}') - "
                + $"operator idle {idleMs / 1000}s, we last held it {heldAgoMs / 1000}s ago, "
                + $"our modal is up - reclaiming and announcing (watchdog)",
                System.Diagnostics.TraceLevel.Warning);

            Radios.DesktopWindowCensus.NoteTheft(
                new Radios.ForegroundTheft(System.DateTime.Now, thief, Title ?? ""));

            Reactivate(own);
            ScheduleReclaimAnnouncement(thief);
        }

        /// <summary>
        /// The disabled state, told honestly. A reclaim was earned on the
        /// evidence and the operator has the watchdog switched off, so nothing
        /// is taken and nothing is said aloud — but the outage is written down
        /// in the same detail a real reclaim would have been, so a later
        /// diagnostic bundle can say "this would have rescued you and you had
        /// it switched off" instead of showing a silent gap with no watchdog
        /// line in it at all.
        ///
        /// <para>Info, not Warning: nothing went wrong and nobody needs
        /// alerting. It is a record of a road not taken, and it belongs beside
        /// the outage it explains. It is also bounded — the cap in the sentinel
        /// still counts, so this appears at most
        /// <see cref="Radios.StrandedFocusSentinel.MaxReclaimsPerIdleStretch"/>
        /// times per idle stretch and then the stand-down line closes it
        /// out.</para>
        ///
        /// <para>No announcement, deliberately. A spoken "I would have taken
        /// the keyboard back" arrives in a window the operator did not ask for
        /// and cannot act on, from an application they told to leave the
        /// foreground alone. Switched off means switched off at the operator's
        /// ears; the trace is for the person reading the bundle
        /// afterwards.</para>
        /// </summary>
        private void ReportSuppressedReclaim(nint fg, in Radios.StrandedFocusSentinel.Sample sample)
        {
            var thief = Radios.DesktopWindowCensus.Describe(fg);
            long idleMs = sample.NowMs - sample.LastInputMs;
            long heldAgoMs = sample.NowMs - _strandedFocus.LastOursMs;
            JJTrace.Tracing.TraceLine(
                $"JJFlexDialog: the foreground was TAKEN from '{Title}' by pid {thief.ProcessId} "
                + $"'{thief.ProcessName}' (class {thief.ClassName}, title '{thief.Title}') - "
                + $"operator idle {idleMs / 1000}s, we last held it {heldAgoMs / 1000}s ago, "
                + $"our modal is up - every condition for a reclaim was met and the keyboard "
                + $"would have been taken back here, but the operator has 'Take the keyboard "
                + $"back' switched off in Settings, Accessibility timing and input preferences, so nothing was taken and "
                + $"nothing was announced (watchdog, disabled by preference)",
                System.Diagnostics.TraceLevel.Info);

            // Recorded in the census either way, with Reclaimed: false so the
            // row tells the truth. Ctrl+J, Alt+W's last row — "who took it,
            // from where, and when" — is the operator's own answer to the
            // outage, and it must not go blank just because the repair was
            // switched off: with the watchdog off, nothing spoke and nothing
            // moved, so that row is the ONLY place they can find out what
            // happened. The theft happened; only the repair did not.
            Radios.DesktopWindowCensus.NoteTheft(
                new Radios.ForegroundTheft(
                    System.DateTime.Now, thief, Title ?? "", Reclaimed: false));
        }

        private System.Windows.Threading.DispatcherTimer? _reclaimAnnounce;

        /// <summary>
        /// Speak the explanation a beat AFTER the grab. A screen reader
        /// flushes its queue on a foreground change and then announces the
        /// new window itself; a sentence spoken at the moment of the grab is
        /// destroyed by it (see memory: speech flushes on window change).
        /// Queued and Critical: it must follow the reader's own announcement
        /// in order, and it must be heard at any verbosity — the operator has
        /// just lived through an outage nothing explained.
        /// </summary>
        private void ScheduleReclaimAnnouncement(Radios.DesktopWindowRecord thief)
        {
            string text = Radios.DesktopWindowCensusSpeech.ReclaimAnnouncement(thief, Title ?? "");
            if (_reclaimAnnounce == null)
            {
                _reclaimAnnounce = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = System.TimeSpan.FromMilliseconds(
                        Radios.StrandedFocusSentinel.ReclaimAnnounceDelayMs)
                };
            }
            var timer = _reclaimAnnounce;
            timer.Stop();
            System.EventHandler? handler = null;
            handler = (_, _) =>
            {
                timer.Stop();
                timer.Tick -= handler;
                Radios.ScreenReaderOutput.Speak(text,
                    Radios.Speech.SpeechIntent.Queue,
                    Radios.VerbosityLevel.Critical,
                    subject: Radios.Speech.SpeechSubject.KeyboardReclaimed);
            };
            timer.Tick += handler;
            timer.Start();
        }

        /// <summary>
        /// Everything one tick knows, for <see cref="Radios.StrandedFocusSentinel.Decide"/>.
        /// The input clock and the tick clock are both milliseconds since
        /// boot, so "last input" lands on the same line as "now".
        /// </summary>
        private Radios.StrandedFocusSentinel.Sample SampleDesktop(nint fg)
        {
            var observation = ObserveDesktopFocus(fg);
            long now = System.Environment.TickCount64;
            int idle = Radios.DesktopWindowCensus.MillisecondsSinceLastInput();
            bool known = idle >= 0;

            bool foreignIsProtected = false;
            if (observation == Radios.StrandedFocusSentinel.Observation.ForeignForeground)
            {
                // A sign-in flow of ours legitimately hands the keyboard to
                // a browser or a credential prompt; and the system prompts —
                // by window class or by owning process (the lock screen
                // arrives with no input at all) — are never ours to take
                // from, whoever raised them.
                foreignIsProtected = Radios.WindowFocusForcer.SignInWindowOpen
                    || Radios.DesktopWindowCensus.IsProtectedForegroundWindow(fg);
            }

            return new Radios.StrandedFocusSentinel.Sample(
                observation,
                NowMs: now,
                LastInputMs: known ? now - idle : 0,
                InputEvidenceKnown: known,
                OurModalIsUp: OurModalIsUp(),
                ForeignIsProtected: foreignIsProtected);
        }

        /// <summary>
        /// True when this dialog is modal in Windows' own terms: its owner is
        /// disabled. That is the exact picture measured on 2026-09-02 — the
        /// selector enabled, the shell behind it enabled=False — and it is
        /// what makes a reclaim defensible: the operator has nothing else of
        /// ours to be using while this window is up.
        /// </summary>
        private bool OurModalIsUp()
        {
            var owner = new WindowInteropHelper(this).Owner;
            return owner != nint.Zero && !NativeFocusProbe.IsWindowEnabled(owner);
        }

        /// <summary>
        /// One look at the desktop, classified for the sentinel. Cross-thread
        /// correct: the focus question is asked of the FOREGROUND window's
        /// thread via GetGUIThreadInfo, not of whichever thread this dialog
        /// happens to run on.
        /// </summary>
        private static Radios.StrandedFocusSentinel.Observation ObserveDesktopFocus(nint fg)
        {
            if (fg == nint.Zero)
                return Radios.StrandedFocusSentinel.Observation.NoForegroundAnywhere;

            uint tid = NativeFocusProbe.GetWindowThreadProcessId(fg, out uint pid);
            if (!IsOurs(fg, pid))
                return Radios.StrandedFocusSentinel.Observation.ForeignForeground;

            var info = NativeFocusProbe.GuiThreadInfo.Create();
            if (NativeFocusProbe.GetGUIThreadInfo(tid, ref info)
                && info.hwndFocus == nint.Zero)
                return Radios.StrandedFocusSentinel.Observation.OursWithDeadFocus;

            return Radios.StrandedFocusSentinel.Observation.Healthy;
        }

        /// <summary>
        /// Is the window in front one of ours? The layer window is not (#749):
        /// it stands in for the other program the operator is working in, and
        /// gives the foreground back there. Counted as ours, that hand-back
        /// would read as a thief taking the keyboard from an idle operator.
        /// </summary>
        internal static bool IsOurs(nint window, uint processId) =>
            processId == (uint)System.Environment.ProcessId && window != LayerWindow.OnScreen;

        private static class NativeFocusProbe
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            internal static extern nint GetForegroundWindow();

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            internal static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            [return: System.Runtime.InteropServices.MarshalAs(
                System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool IsWindowEnabled(nint hWnd);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            [return: System.Runtime.InteropServices.MarshalAs(
                System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo info);

            [System.Runtime.InteropServices.StructLayout(
                System.Runtime.InteropServices.LayoutKind.Sequential)]
            internal struct GuiThreadInfo
            {
                public int cbSize;
                public int flags;
                public nint hwndActive;
                public nint hwndFocus;
                public nint hwndCapture;
                public nint hwndMenuOwner;
                public nint hwndMoveSize;
                public nint hwndCaret;
                public Rect rcCaret;

                internal static GuiThreadInfo Create() => new()
                {
                    cbSize = System.Runtime.InteropServices.Marshal
                        .SizeOf<GuiThreadInfo>()
                };
            }

            [System.Runtime.InteropServices.StructLayout(
                System.Runtime.InteropServices.LayoutKind.Sequential)]
            internal struct Rect
            {
                public int Left, Top, Right, Bottom;
            }
        }

        /// <summary>
        /// Creates a standard OK/Cancel button panel.
        /// Call this from subclass constructors or XAML code-behind to add
        /// a consistent button row at the bottom of the dialog.
        /// </summary>
        /// <param name="okText">Text for the OK button (default "OK")</param>
        /// <param name="cancelText">Text for the Cancel button (default "Cancel")</param>
        /// <param name="onOk">Action to run when OK is clicked. If it returns without
        /// setting DialogResult, the dialog sets DialogResult = true and closes.</param>
        /// <param name="onCancel">Optional action for Cancel. Default just closes.</param>
        /// <returns>A StackPanel containing the buttons, ready to add to your layout.</returns>
        protected StackPanel CreateButtonPanel(
            Action? onOk = null,
            Action? onCancel = null,
            string? okText = null,
            string? cancelText = null)
        {
            okText ??= Radios.Lexicon.Get("connect.dialog.ok");
            cancelText ??= Radios.Lexicon.Get("connect.dialog.cancel");

            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };

            string okAccessName = okText.Replace("_", "");
            var okButton = new Button
            {
                Content = okText,
                MinWidth = 80,
                Height = 28,
                Margin = new Thickness(0, 0, 8, 0),
                IsDefault = true  // Enter key triggers this
            };
            AutomationProperties.SetName(okButton, okAccessName);
            SetAccessKeyProperty(okButton, okText);
            okButton.Click += (s, e) =>
            {
                onOk?.Invoke();
                // If the onOk handler didn't set DialogResult, record it now.
                // Via CloseWithResult, so a dialog realised with Show() closes
                // instead of throwing — see that method's comment (#159).
                if (DialogResult == null)
                {
                    CloseWithResult(true);
                }
            };

            string cancelAccessName = cancelText.Replace("_", "");
            var cancelButton = new Button
            {
                Content = cancelText,
                MinWidth = 80,
                Height = 28,
                IsCancel = true  // ESC also triggers this (backup to PreviewKeyDown)
            };
            AutomationProperties.SetName(cancelButton, cancelAccessName);
            SetAccessKeyProperty(cancelButton, cancelText);
            cancelButton.Click += (s, e) =>
            {
                onCancel?.Invoke();
                if (DialogResult == null)
                {
                    CloseWithResult(false);
                }
            };

            panel.Children.Add(okButton);
            panel.Children.Add(cancelButton);

            return panel;
        }

        /// <summary>
        /// Creates a button panel with OK, Cancel, and Apply buttons.
        /// </summary>
        protected StackPanel CreateButtonPanelWithApply(
            Action? onOk = null,
            Action? onApply = null,
            Action? onCancel = null,
            string? okText = null,
            string? applyText = null,
            string? cancelText = null)
        {
            applyText ??= Radios.Lexicon.Get("connect.dialog.apply");

            var panel = CreateButtonPanel(onOk, onCancel, okText, cancelText);

            // Insert Apply button before Cancel
            string applyAccessName = applyText.Replace("_", "");
            var applyButton = new Button
            {
                Content = applyText,
                MinWidth = 80,
                Height = 28,
                Margin = new Thickness(0, 0, 8, 0)
            };
            AutomationProperties.SetName(applyButton, applyAccessName);
            SetAccessKeyProperty(applyButton, applyText);
            applyButton.Click += (s, e) =>
            {
                onApply?.Invoke();
                // Apply doesn't close — user stays in dialog
            };

            // Insert before the Cancel button (last child)
            panel.Children.Insert(panel.Children.Count - 1, applyButton);

            return panel;
        }

        /// <summary>
        /// Extract the access key letter from underscore-prefixed text (e.g. "_OK" → "Alt+O")
        /// and set both AccessKey and AcceleratorKey for screen reader compatibility.
        /// NVDA reads AcceleratorKey, JAWS reads the underscore access key from Content.
        /// </summary>
        private static void SetAccessKeyProperty(System.Windows.UIElement element, string text)
        {
            int idx = text.IndexOf('_');
            if (idx >= 0 && idx < text.Length - 1)
            {
                char key = char.ToUpper(text[idx + 1]);
                string combo = $"Alt+{key}";
                AutomationProperties.SetAccessKey(element, combo);
                AutomationProperties.SetAcceleratorKey(element, combo);
            }
        }

        /// <summary>
        /// Helper to show this dialog modally and return the result.
        /// Wraps ShowDialog() with standard error handling.
        /// </summary>
        public bool? ShowModalDialog()
        {
            // #331. Every modal of ours claims the operator's attention while
            // it is up, and the claim is made HERE because this is the one
            // chokepoint every WPF dialog in the app goes through — one place
            // to state the rule instead of one per dialog, none of which would
            // be remembered by the next author.
            //
            // What the claim buys: ConnectingForm's 200 ms focus-reclaim timer
            // stands down and drops its TopMost, so a dialog raised during a
            // connect can actually be reached. Before this, a modal error box
            // raised by a mid-connect disconnect sat underneath a top-most
            // window that re-activated itself five times a second — which for a
            // blind operator is an application that is unusable and
            // unexplainable at the same time.
            Radios.WindowFocusForcer.PushAttentionWindow();
            try
            {
                return ShowDialog();
            }
            catch (InvalidOperationException)
            {
                // Can happen if window was already closed or owner is invalid
                return false;
            }
            finally
            {
                Radios.WindowFocusForcer.PopAttentionWindow();
            }
        }
    }
}
