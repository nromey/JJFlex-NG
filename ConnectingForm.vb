Imports System.Threading
Imports System.Windows.Forms
Imports JJTrace
Imports Radios

''' <summary>
''' WinForms "Connecting..." window that holds focus during radio connection
''' and SmartLink authentication.
'''
''' Stuck-modal-escape architecture (2026-05-04): the form runs on its OWN
''' message-pump thread so Escape and the X close button respond even while
''' Start() blocks the main UI thread in its station-name-wait loop. The
''' cancel handler raises a thread-safe flag (FlexBase.RequestCancel) that
''' Start() polls; Start exits with LastStartFailureReason="Cancelled by user"
''' and the existing failure path runs the cleanup.
'''
''' Subscribes to ConnectionProfiler.EventRecorded for state-aware text + the
''' counting earcons (1 / 1+1 / 1+1+1). Phase announcements only fire if a
''' phase takes longer than 500 ms so fast LAN connects stay silent.
'''
''' Task #212 (2026-08-26): the phase announcements named the MOMENTS and
''' nothing covered the WAITS between them, which is where all the time goes.
''' The decision about what to say, and when, now lives in
''' Radios.ConnectNarrator so it can be tested without a radio; this class is
''' the adapter that applies each step to a label, a voice and an earcon.
'''
''' Two timers manage time-bound escalation:
'''   - 60 s wall clock: surface a diagnostic-rich "Keep waiting / Cancel"
'''     dialog using recent ConnectionProfiler events.
'''   - 5 min wall clock: hard auto-cancel ceiling (per
'''     project_dialog_escape_rule.md — "forced taskkill is the worst-case
'''     escape path"; auto-cancel is the next-worst-case and we provide it
'''     before the user has to reach for taskkill).
'''
''' A third, one-shot, decides whether the opening sentence is said at all
''' (Sprint 45 Track A2, #544). The window arrives with its TITLE only; the
''' picker's "Connecting to X over Y" is added and spoken at
''' ConnectNarrator.OpeningLineThresholdMs, and only if the connect is still
''' reaching the radio then. See OnOpeningLineThreshold for the measurements.
'''
''' And when it closes, it hands the foreground to its owner ITSELF (#545) -
''' see HandForegroundToOwner - rather than trusting Windows to do so.
''' </summary>
Public Class ConnectingForm
    Inherits Form

    Private ReadOnly _statusLabel As Label
    Private ReadOnly _focusTimer As System.Windows.Forms.Timer
    Private ReadOnly _escalationTimer As System.Windows.Forms.Timer
    Private ReadOnly _autoCancelTimer As System.Windows.Forms.Timer
    ''' <summary>One shot at <see cref="Radios.ConnectNarrator.OpeningLineThresholdMs"/>:
    ''' does the opening sentence get said? Started only for a real radio connect.</summary>
    Private ReadOnly _openingLineTimer As System.Windows.Forms.Timer
    ''' <summary>The sentence withheld at arrival - the picker's lead, or the
    ''' plain "Connecting to X..." - released by <see cref="OnOpeningLineThreshold"/>.</summary>
    Private ReadOnly _openingLine As String
    ''' <summary>
    ''' The cancel: True when it won, False when the open had already been
    ''' committed and the radio stays open (#1405, #1436, repair round 8). It
    ''' is decided under the open's own gate, so nothing is said about the
    ''' connection until it has its answer.
    ''' </summary>
    Private ReadOnly _cancelCallback As Func(Of Boolean)
    Private ReadOnly _profiler As Radios.ConnectionProfiler
    Private ReadOnly _radioName As String
    Private _profilerHandler As Action(Of String, Long, Dictionary(Of String, Object))
    Private ReadOnly _narrator As Radios.ConnectNarrator
    ''' <summary>The heartbeat currently covering this wait, so the escalation
    ''' prompt can silence it and put it back if the operator keeps waiting.</summary>
    Private _armedVoice As Radios.ConnectWaitVoice
    Private _cancelHandled As Boolean = False
    ''' <summary>True when WE closed the form because the connect finished.
    ''' Distinguishes our own Close() from the operator pressing X or Alt+F4,
    ''' which WinForms reports identically as CloseReason.UserClosing.</summary>
    Private _programmaticClose As Boolean = False
    Private _escalationActive As Boolean = False
    ''' <summary>The Win32 owner - the shell's HWND - or Zero for none. See
    ''' <see cref="AdoptOwner"/> for why this is a raw handle and not Owner.</summary>
    Private _ownerHandle As IntPtr
    ''' <summary>True for a connect's window created before the shell had a
    ''' window: the shell adopts it mid-connect, and a cancel waits for that
    ''' before it closes (<see cref="Radios.ConnectingCancelClose"/>).</summary>
    Private ReadOnly _ownerExpected As Boolean
    ''' <summary>True when the route that raised this window closes it itself
    ''' onto its successor once a cancelled connect unwinds (startup
    ''' auto-connect and its Try Again): a cancel then waits for the owner with
    ''' no ceiling (<see cref="Radios.ConnectingCancelClose.CloseNow"/>).</summary>
    Private ReadOnly _routeClosesIt As Boolean
    ''' <summary>True once a won cancel's own timer has decided to close. Any
    ''' other close gesture before that (the X, Alt+F4) waits for it, so it
    ''' cannot destroy the window before the shell owns it.</summary>
    Private _cancelCloseDue As Boolean = False
    ''' <summary>
    ''' The connect attempt this window belongs to, set by the code that raises
    ''' it before the window is shown (#1453, repair 2). A won cancel hands its
    ''' sentence on under this attempt, so an ending published late, after a
    ''' newer attempt has begun, is refused rather than said into it. Nothing
    ''' for a window with no connect behind it.
    ''' </summary>
    Private _landingAttempt As Object

    ''' <summary>Set the attempt this window belongs to (#1453); see <see cref="_landingAttempt"/>.</summary>
    Friend Sub SetLandingAttempt(attempt As Object)
        _landingAttempt = attempt
    End Sub

    Private Const EscalationIntervalMs As Integer = 60_000      ' 60 s
    Private Const AutoCancelCeilingMs As Integer = 300_000       ' 5 min

    ''' <summary>
    ''' Construct the connecting modal. Caller passes the radio's display name
    ''' and the cancel callback (typically <c>RigControl.RequestCancel</c>).
    ''' Optionally wires up to a ConnectionProfiler so the modal updates text
    ''' as the connection moves through phases.
    ''' </summary>
    ''' <param name="lead">
    ''' The sentence the radio picker spoke as it handed the connect on — see
    ''' <c>RigSelectorDialog.SelectedConnectingLine</c>, which composes it and is
    ''' the only place its wording lives. It becomes this window's opening line
    ''' so the operator gets it even though the picker's own utterance was made
    ''' across a window change and may have been flushed. Nothing to carry means
    ''' the plain form as before. Task #93.
    ''' </param>
    ''' <param name="ownerHandle">
    ''' The shell's window handle, when it has one, so this form is created
    ''' OWNED by the shell in Windows' own terms. Zero when the shell has no
    ''' handle yet (the launch route), in which case openTheRadio hands it over
    ''' through <see cref="AdoptOwner"/> the moment the shell is shown. Why a
    ''' raw handle and not Owner: this form runs on its own thread, and the
    ''' managed Owner property refuses a form from another thread; the Win32
    ''' relationship underneath has no such rule.
    ''' </param>
    Public Sub New(radioName As String, cancelCallback As Func(Of Boolean), profiler As Radios.ConnectionProfiler,
                   Optional lead As String = Nothing, Optional ownerHandle As IntPtr = Nothing,
                   Optional routeClosesIt As Boolean = False)
        ' Before anything can create the handle: CreateParams reads it.
        _ownerHandle = ownerHandle
        _ownerExpected = Radios.ConnectingCancelClose.OwnerExpected(ownerHandle <> IntPtr.Zero, cancelCallback IsNot Nothing)
        _routeClosesIt = routeClosesIt
        _radioName = If(radioName, Radios.Lexicon.Get("connect.connecting.default_radio_name"))
        _cancelCallback = cancelCallback
        _profiler = profiler

        Text = Radios.Lexicon.Get("connect.connecting.title")
        Width = 420
        Height = 150
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterScreen
        TopMost = True
        ShowInTaskbar = False
        MaximizeBox = False
        MinimizeBox = False
        ' ControlBox = True so the X close button is visible. Aviation framing:
        ' the X is the ONE explicit cancel control; no other Tab stops exist.
        ControlBox = True
        KeyPreview = True

        AccessibleName = Radios.Lexicon.Get("connect.connecting.title")
        AccessibleRole = AccessibleRole.Dialog

        ' The lead is already a finished sentence, so it is carried whole rather
        ' than having the plain form's trailing ellipsis bolted onto its end.
        Dim initialMessage = If(String.IsNullOrWhiteSpace(lead),
                                Radios.Lexicon.Get("connect.connecting.initial", ("radioName", _radioName)),
                                Radios.Lexicon.Get("connect.connecting.initial_lead", ("lead", lead.Trim())))
        _openingLine = initialMessage

        ' WITHHELD AT ARRIVAL for a real radio connect (#544). A screen reader
        ' announces this window as it takes the foreground - the title, then
        ' the dialog's text - and this label IS the dialog's text. With the
        ' sentence here from the first frame the arrival ran three and a half
        ' seconds, on a window measured to live 626 ms warm and 1,327 ms cold,
        ' so every LAN connect cut it mid-sentence at a different word. Now the
        ' arrival is the one-word title, which completes on any connect longer
        ' than about a second, and the sentence is added by
        ' OnOpeningLineThreshold only once the connect has proven slow enough
        ' for it to matter. Text and accessible name move together: what the
        ' screen shows and what the reader says are the same thing.
        '
        ' An account pass (no profiler) is not a connect and keeps its sentence
        ' from the start - that window's contract is the picker's (task #294).
        Dim isRadioConnect = _profiler IsNot Nothing
        Dim shownAtArrival = If(isRadioConnect, String.Empty, initialMessage)
        _statusLabel = New Label() With {
            .Text = shownAtArrival,
            .Dock = DockStyle.Fill,
            .TextAlign = ContentAlignment.MiddleCenter,
            .Font = New Drawing.Font(Font.FontFamily, 11),
            .AccessibleName = shownAtArrival,
            .AccessibleRole = AccessibleRole.StaticText,
            .TabStop = False
        }
        Controls.Add(_statusLabel)

        ' Focus reclaim — pulls focus back from stray windows. Yields while a
        ' sign-in window is open (round 26 armistice, 2026-08-06): this timer
        ' was built in an earlier round to steal focus back from the Auth0
        ' browser window, and it dutifully fought the sign-in dialog's own
        ' focus watchdog four times a second — "sm connec sm connec sm connec
        ' ... connecting" heard live. Sign-in windows are friendly now; the
        ' operator's keyboard belongs in them.
        '
        ' #331 widened the stand-down from sign-in windows to EVERY modal we
        ' raise, and made it cover z-order as well as focus. Standing the timer
        ' down alone is not enough: this form is TopMost, so a message box owned
        ' by the shell sits UNDERNEATH it however the focus argument comes out.
        ' A screen reader would still read the dialog, which is the half that
        ' matters most here — but a sighted helper looking at the same screen
        ' would see a connecting box and no explanation at all.
        '
        ' Our own escalation prompt is the exception, and it is checked first:
        ' it is owned by this form specifically so it INHERITS topmost, so
        ' dropping topmost for it would undo the thing that makes it reachable.
        ' _escalationActive is already the flag for "our own prompt is up".
        _focusTimer = New System.Windows.Forms.Timer() With {.Interval = 200}
        AddHandler _focusTimer.Tick, Sub(s, e)
                                         If _escalationActive Then Return

                                         Dim standDown = Radios.WindowFocusForcer.FocusReclaimShouldYield
                                         If TopMost = standDown Then TopMost = Not standDown

                                         If Visible AndAlso Not ContainsFocus AndAlso Not standDown Then
                                             Activate()
                                         End If
                                     End Sub
        _focusTimer.Start()

        ' Escalation timer: raises the "Connection slow — keep waiting?" dialog
        ' every 60 s with diagnostic-rich text from the most recent profiler
        ' events. User chooses Keep waiting (resets the timer for another 60 s)
        ' or Cancel (same as Escape).
        ' Only run escalation + auto-cancel if a real cancel callback is wired.
        ' The account-pass constructor below passes none — the WPF picker's brief
        ' SmartLink passes have no meaningful cancel path, and running those
        ' timers there would surface a confusing dialog.
        _escalationTimer = New System.Windows.Forms.Timer() With {.Interval = EscalationIntervalMs}
        AddHandler _escalationTimer.Tick, AddressOf OnEscalationTick

        _autoCancelTimer = New System.Windows.Forms.Timer() With {.Interval = AutoCancelCeilingMs}
        AddHandler _autoCancelTimer.Tick, AddressOf OnAutoCancelTick

        _openingLineTimer = New System.Windows.Forms.Timer() With {.Interval = Radios.ConnectNarrator.OpeningLineThresholdMs}
        AddHandler _openingLineTimer.Tick, AddressOf OnOpeningLineThreshold

        If _cancelCallback IsNot Nothing Then
            _escalationTimer.Start()
            _autoCancelTimer.Start()
        End If

        _narrator = New Radios.ConnectNarrator(_radioName)

        If _profiler IsNot Nothing Then
            _profilerHandler = AddressOf OnProfilerEvent
            AddHandler _profiler.EventRecorded, _profilerHandler
        End If

        ' The connect leg runs BEFORE the first profiler event this form cares
        ' about. Over SmartLink that stretch is a session, a sign-in, a hole
        ' punch and a TLS handshake, and until #212 nothing said a word during
        ' any of it. Armed here, at the moment the window appears, so the clock
        ' runs from when the operator started waiting rather than from whenever
        ' the radio first answers.
        '
        ' ONLY FOR A REAL RADIO CONNECT, which is what having a profiler means.
        ' The picker's SmartLink account passes put this same window up, and they
        ' are not connects — this narrator's lines are all about a radio and its
        ' setup phases. They bring their OWN heartbeat instead, through the
        ' account-pass constructor below (task #294).
        If _profiler IsNot Nothing Then
            _armedVoice = _narrator.OpeningVoice()
            ArmWaitVoice(_armedVoice)
            ' And the one-shot that decides whether the opening sentence is
            ' ever said. Same condition as the heartbeat: a real connect.
            _openingLineTimer.Start()
        End If
    End Sub

    ''' <summary>
    ''' This window for a wait that is NOT a radio connect — the picker's
    ''' SmartLink account passes.
    ''' </summary>
    ''' <param name="statusLine">
    ''' The finished sentence describing the operation, composed by whoever
    ''' started it. Same contract as <c>lead</c> above: the caller owns the
    ''' wording because the caller is the only thing that knows what is
    ''' happening.
    ''' </param>
    ''' <param name="waitVoice">
    ''' The heartbeat to run while the pass does. Nothing for a wait that should
    ''' stay silent.
    ''' </param>
    ''' <remarks>
    ''' <para><b>This replaces a constructor that SCRAPED ITS SUBJECT out of a
    ''' status string (task #294).</b> The old one-argument overload took
    ''' "Connecting to SmartLink..." and ran a private <c>ExtractRadioName</c>
    ''' over it looking for a "Connecting to " prefix, so the window believed
    ''' the radio it was connecting to was called "SmartLink" — or, when the
    ''' prefix did not match, "radio".</para>
    ''' <para>That is why the picker's refresh passes were SILENT. The #212
    ''' progress heartbeat had to be gated off wherever the scrape was in play,
    ''' because it would have announced "Still connecting to radio." during an
    ''' operation that is not a connect and has no radio — so the operator
    ''' pressed something, an account refresh ran for seconds, and nothing said
    ''' it was happening. A blind operator has no spinner: a refresh that takes
    ''' several seconds and says nothing is indistinguishable from one that did
    ''' nothing.</para>
    ''' <para>The silence was the symptom; the borrowing was the defect. A
    ''' window that gets its subject by parsing a sentence cannot be relied on
    ''' to name anything, and every future reuse inherits that. So the subject
    ''' is passed in, and there is no longer a constructor that can guess.</para>
    ''' <para>Still ONE window rather than a second progress surface. What this
    ''' window does here — hold the foreground while SmartLink auth may raise a
    ''' browser, and give the wait a voice — is identical for both operations.
    ''' Only the words differ, and words are what a caller supplies.</para>
    ''' </remarks>
    ''' <param name="ownerHandle">
    ''' The window that asked for the pass - the radio picker - so that when
    ''' this one closes the foreground goes back there and not to whatever is
    ''' next in the Z-order. Zero for none. (Sprint 45 Track A2; Track A left
    ''' this one unowned.)
    ''' </param>
    Public Sub New(statusLine As String, waitVoice As Radios.ConnectWaitVoice,
                   Optional ownerHandle As IntPtr = Nothing)
        ' No radio name, no cancel callback and no profiler: this is not a
        ' connect. Without a cancel callback the escalation and auto-cancel
        ' timers stay parked, which is what the old overload relied on too —
        ' there is nothing here for a "Connection slow — keep waiting?" prompt
        ' to cancel.
        Me.New(Nothing, Nothing, Nothing, statusLine, ownerHandle)

        _armedVoice = waitVoice
        ArmWaitVoice(waitVoice)
    End Sub

    ''' <summary>
    ''' When a sign-in window is already up as this form appears, don't take
    ''' focus even once on Show — the half-second-later focus squash was the
    ''' whole round 25 problem. The user's keyboard stays in the sign-in form.
    '''
    ''' <para>#331 widened this from sign-in windows to any modal of ours that
    ''' is already in front of the operator, for the same reason and by the same
    ''' rule the reclaim timer now uses. One question, asked in both places.</para>
    ''' </summary>
    Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
        Get
            Return Radios.WindowFocusForcer.FocusReclaimShouldYield
        End Get
    End Property

    ''' <summary>
    ''' Update the status message (thread-safe).
    ''' </summary>
    Public Sub UpdateStatus(message As String)
        If IsDisposed Then Return
        If InvokeRequired Then
            Try
                BeginInvoke(Sub() UpdateStatus(message))
            Catch
                ' Form may have closed mid-invoke — ignore.
            End Try
            Return
        End If
        _statusLabel.Text = message
        _statusLabel.AccessibleName = message
    End Sub

    ''' <summary>
    ''' Close the form (thread-safe).
    ''' </summary>
    ''' <summary>
    ''' Dismiss the form because the connect FINISHED — success or a failure the
    ''' caller is already reporting. Not a cancellation.
    ''' </summary>
    Public Sub CloseForm()
        If IsDisposed Then Return
        If InvokeRequired Then
            Try
                BeginInvoke(Sub() CloseForm())
            Catch
            End Try
            Return
        End If
        StopTimers()
        ' MUST be set before Close(). WinForms reports a programmatic
        ' Form.Close() as CloseReason.UserClosing - indistinguishable from the
        ' X button - so without this flag OnFormClosing treated every
        ' SUCCESSFUL connect as the operator cancelling: it spoke "Connection
        ' attempt cancelled" at Critical over the real announcements, cancelled
        ' the close, and invoked the cancel callback. Found 2026-08-17 in a
        ' verbose speech trace, sitting between "Connected to Unknown" and
        ' "Connected to FLEX-8600".
        _programmaticClose = True
        Close()
    End Sub

    ' ── Who owns this window, and why it matters when it closes ───────────
    '
    ' When the foreground window is destroyed, Windows hands activation to its
    ' OWNER if the owner is visible and enabled, and otherwise to whatever is
    ' next in the Z-order. This form had no owner - it cannot have a managed
    ' one, being on its own thread - and a WinForms form with ShowInTaskbar =
    ' False and no owner is given a HIDDEN owner window of its own, purely to
    ' keep it off the taskbar. So when this form closed at the end of a
    ' connect, Windows found an invisible owner, skipped it, and for 74 ms
    ' GetForegroundWindow() returned 0 before the shell picked the foreground
    ' up by other means (measured 2026-09-05, Sprint 45 Track A). That hidden
    ' window is the unexplained owner handle in the trace - the one that was
    ' "not the main window".
    '
    ' Owned by the shell instead, the close hands the foreground straight to
    ' the shell: one transition, to a window of ours, which is what a screen
    ' reader can announce cleanly. Cross-thread ownership is ordinary Win32 -
    ' it is only the WinForms Owner property that objects - so the owner is
    ' set at the handle level: through CreateParams when it is known at
    ' construction (menu route), and through SetWindowLongPtr when the shell
    ' only gains a handle after this form is already up (launch route).

    Protected Overrides ReadOnly Property CreateParams As CreateParams
        Get
            Dim cp = MyBase.CreateParams
            ' After the base class has had its say: this is exactly where
            ' WinForms substitutes its hidden taskbar-owner window, and the
            ' shell must win over that.
            If _ownerHandle <> IntPtr.Zero Then cp.Parent = _ownerHandle
            Return cp
        End Get
    End Property

    ''' <summary>
    ''' Make <paramref name="ownerHandle"/> this form's Win32 owner now, on a
    ''' form that already exists. Thread-safe: marshals to the form's own pump.
    ''' Used on the launch route, where the shell has no window until it is
    ''' shown mid-connect, by which time this form has been up for a while.
    ''' </summary>
    Public Sub AdoptOwner(ownerHandle As IntPtr)
        If ownerHandle = IntPtr.Zero OrElse IsDisposed Then Return
        If InvokeRequired Then
            Try
                BeginInvoke(Sub() AdoptOwner(ownerHandle))
            Catch
                ' Closed mid-call - nothing left to own.
            End Try
            Return
        End If
        _ownerHandle = ownerHandle
        If IsHandleCreated Then
            SetWindowOwner(Handle, ownerHandle)
            Tracing.TraceLine("ConnectingForm: now owned by the shell window", TraceLevel.Info)
        End If
    End Sub

    Private Const GWLP_HWNDPARENT As Integer = -8

    ' SetWindowLongPtr does not exist as an export on 32-bit user32; the
    ' header maps it to SetWindowLong. Both arches ship, so both are declared
    ' and the pointer size picks.
    <System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint:="SetWindowLongPtrW", SetLastError:=True)>
    Private Shared Function SetWindowLongPtr64(hWnd As IntPtr, nIndex As Integer, dwNewLong As IntPtr) As IntPtr
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint:="SetWindowLongW", SetLastError:=True)>
    Private Shared Function SetWindowLong32(hWnd As IntPtr, nIndex As Integer, dwNewLong As Integer) As Integer
    End Function

    Private Shared Sub SetWindowOwner(hWnd As IntPtr, owner As IntPtr)
        ' The return is the PREVIOUS owner, which nothing here needs; a zero
        ' with a last-error set is the only failure signal and is traced.
        Dim previous As IntPtr
        If IntPtr.Size = 8 Then
            previous = SetWindowLongPtr64(hWnd, GWLP_HWNDPARENT, owner)
        Else
            previous = New IntPtr(SetWindowLong32(hWnd, GWLP_HWNDPARENT, owner.ToInt32()))
        End If
        If previous = IntPtr.Zero Then
            Dim err = System.Runtime.InteropServices.Marshal.GetLastWin32Error()
            If err <> 0 Then
                Tracing.TraceLine($"ConnectingForm: SetWindowLongPtr(GWLP_HWNDPARENT) failed, error {err}", TraceLevel.Warning)
            End If
        End If
    End Sub

    ' ── The progress heartbeat ────────────────────────────────────────────
    '
    ' ProgressVoice is the mechanism discovery already uses, and #212 asked for
    ' the connect walk to use the same one rather than grow a second. Two
    ' details are load-bearing:
    '
    '   * Armed with NO OPENING LINE. Whatever just changed phase has already
    '     said what is happening; the heartbeat exists only to keep saying
    '     "still". ProgressVoice treats an empty opening as nothing to speak, so
    '     the first word arrives one repeat interval in — which is why a fast
    '     LAN connect, whose phases are sub-second, never hears any of this.
    '
    '   * STOPPED whenever the wait it covered ends, including on the way out
    '     through cancel and close. A heartbeat that outlives its wait is worse
    '     than the silence it replaced: it reassures an operator about work that
    '     finished or failed.

    Private Sub ArmWaitVoice(voice As Radios.ConnectWaitVoice)
        If voice Is Nothing Then Return
        If Not Radios.ScreenReaderOutput.SpeakConnectionProgressEnabled Then Return
        Try
            Radios.ProgressVoice.Start(voice.What,
                                       Nothing, Nothing,
                                       voice.StillTerse, voice.StillChatty,
                                       voice.RepeatMs, voice.MaxMs)
        Catch ex As Exception
            Tracing.TraceLine("ConnectingForm: progress voice failed to start: " & ex.Message, TraceLevel.Warning)
        End Try
    End Sub

    Private Shared Sub StopWaitVoice(reason As String)
        Try
            Radios.ProgressVoice.Stop(reason)
        Catch
        End Try
    End Sub

    ' ── State-aware text + counting-earcon dispatch ───────────────────────

    Private Sub OnProfilerEvent(eventName As String, elapsedMs As Long, data As Dictionary(Of String, Object))
        ' This fires on whatever thread RecordEvent was called from (FlexLib
        ' receive thread, the Start() thread, etc.). Marshal to the modal's
        ' own message pump.
        If IsDisposed Then Return
        Try
            BeginInvoke(Sub() HandleProfilerEvent(eventName, elapsedMs, data))
        Catch
        End Try
    End Sub

    Private Sub HandleProfilerEvent(eventName As String, elapsedMs As Long, data As Dictionary(Of String, Object))
        If IsDisposed Then Return

        Dim step_ = _narrator.OnEvent(eventName, data)
        ApplyStep(step_, "connect: " & eventName)
    End Sub

    ' ── The opening line, at the threshold ────────────────────────────────
    '
    ' #544. The window arrived with its title only (see the constructor). If
    ' the connect is STILL reaching the radio when this fires, the picker's
    ' sentence goes on the window and into the operator's ear, where it now
    ' has a stable window under it and time to be heard. If the connect has
    ' already moved on - a phase event put its own text up - the sentence is
    ' history and the narrator says so by returning nothing. If the connect
    ' finished inside the threshold this timer was stopped with the others and
    ' the outcome speaks alone.
    '
    ' The DECISION is ConnectNarrator.OpeningLineDue, so Radios.Tests can pin
    ' it without a window; this is the adapter, as for every other step.

    Private Sub OnOpeningLineThreshold(sender As Object, e As EventArgs)
        _openingLineTimer.Stop()
        If _cancelHandled OrElse IsDisposed Then Return

        Dim step_ = _narrator.OpeningLineDue(_openingLine)
        If step_ Is Nothing OrElse step_.IsEmpty Then
            Tracing.TraceLine($"ConnectingForm: {Radios.ConnectNarrator.OpeningLineThresholdMs} ms in and the connect has moved on - opening line not said", TraceLevel.Info)
            Return
        End If

        Tracing.TraceLine($"ConnectingForm: still reaching the radio at {Radios.ConnectNarrator.OpeningLineThresholdMs} ms - showing and speaking the opening line", TraceLevel.Info)
        ApplyStep(step_, "opening line")
    End Sub

    ''' <summary>
    ''' Apply one narration step to the window: its label, the voice, the
    ''' counting earcon and the heartbeat. One funnel for the profiler's
    ''' events and for the opening-line threshold, so both say things the same
    ''' way at the same verbosity and under the same subject.
    ''' </summary>
    Private Sub ApplyStep(step_ As Radios.ConnectNarrationStep, source As String)
        If step_ Is Nothing OrElse step_.IsEmpty Then Return

        If step_.StopVoice Then StopWaitVoice(source)

        If step_.StatusText IsNot Nothing Then UpdateStatus(step_.StatusText)

        ' Phase announcements ride at Chatty. Critical-level events (errors,
        ' cancel, timeout) are spoken elsewhere at Critical so they pierce
        ' verbosity-off.
        If step_.Speak AndAlso step_.StatusText IsNot Nothing _
           AndAlso Radios.ScreenReaderOutput.SpeakConnectionProgressEnabled Then
            Try
                ' Keyed as progress (#503): "Connected to X. Waiting for
                ' slice..." is covered by the next phase, and by this window
                ' closing. It was dropped five times on 2026-09-01 as
                ' "stale" - correctly, but for the wrong reason - and under
                ' the subject it is retired because something newer covers
                ' it, not because its word count ran out.
                Radios.ScreenReaderOutput.Speak(step_.StatusText,
                    Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Chatty,
                    subject:=Radios.Speech.SpeechSubject.Progress)
            Catch
            End Try
        End If

        ' The reason a connect died, said HERE rather than after this window is
        ' torn down. Critical: a failed connect is a state change the operator
        ' has to hear whatever their verbosity, and it is not "connection
        ' progress" they can have switched off.
        If step_.SpeakExtra IsNot Nothing Then
            Try
                Radios.ScreenReaderOutput.Speak(step_.SpeakExtra, VerbosityLevel.Critical, True)
            Catch
            End Try
        End If

        ' Counting earcon for the new phase. In practice that is TWO tones or
        ' THREE, never one: ConnectNarrator only announces transitions, and it
        ' starts at phase 1, so phase 1 never arrives as a transition. #383
        ' filed that; Noel ruled 2026-08-29 that the bottom rung should not
        ' sound, so this is settled rather than outstanding. The comment used to
        ' say "1 / 1+1 / 1+1+1" and described a sound the application has never
        ' emitted.
        If step_.PlayPhaseTone Then
            Try
                JJFlexWpf.EarconPlayer.ConnectPhaseTone(step_.Phase)
            Catch ex As Exception
                Tracing.TraceLine("ConnectingForm: phase earcon failed: " & ex.Message, TraceLevel.Warning)
            End Try
        End If

        ' Armed LAST, so the heartbeat's clock starts after whatever this event
        ' had to say rather than racing it.
        If step_.Arm IsNot Nothing Then
            _armedVoice = step_.Arm
            ArmWaitVoice(step_.Arm)
        ElseIf step_.StopVoice Then
            _armedVoice = Nothing
        End If
    End Sub

    ' ── Cancel paths: Escape, X close, escalation, auto-cancel ────────────

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        ' Escape ALWAYS cancels — no confirmation, no time gating, no waiting
        ' for the modal to escalate first. Aviation framing: quick decisive
        ' abort. Per project_no_silent_keystrokes_rule.md, the cancel speech
        ' is Critical so it pierces verbosity-off.
        If e.KeyCode = Keys.Escape Then
            e.Handled = True
            RequestCancel(Radios.Lexicon.Get("connect.connecting.cancelled"))
            Return
        End If
        MyBase.OnKeyDown(e)
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        ' X close button (and Alt+F4) route through here. If the close came
        ' via our internal Close() after RequestCancel, _cancelHandled is true
        ' and we let the close proceed silently. Otherwise the user clicked X
        ' or pressed Alt+F4 — treat as cancel.
        If Not _cancelHandled AndAlso Not _programmaticClose _
           AndAlso e.CloseReason = CloseReason.UserClosing Then
            e.Cancel = True
            RequestCancel(Radios.Lexicon.Get("connect.connecting.cancelled"))
            Return
        End If
        ' A second close gesture after a won cancel, before the cancel's own
        ' timer has decided to close (repair 1): it waits for that timer, which
        ' closes onto the shell once the shell owns this window. Let through, it
        ' destroyed the window at once, with no owner to hand the foreground to.
        If _cancelHandled AndAlso Not _programmaticClose AndAlso Not _cancelCloseDue _
           AndAlso e.CloseReason = CloseReason.UserClosing Then
            e.Cancel = True
            Tracing.TraceLine("ConnectingForm: a second close after the cancel; it closes with the cancel, once the shell owns this window", TraceLevel.Info)
            Return
        End If
        MyBase.OnFormClosing(e)
        If e.Cancel Then Return

        ' The close is going ahead, however it was asked for - the connect
        ' finished, the operator cancelled, the ceiling fired. Nothing on a
        ' clock may run past this point, and the foreground goes to the owner
        ' NOW, while this window still holds it (#545).
        StopTimers()
        HandForegroundToOwner()
    End Sub

    ' ── Handing the foreground on, rather than dropping it ─────────────────
    '
    ' #545. Track A made the shell this window's Win32 owner so that, on the
    ' documented rule, destroying the active window would activate its owner.
    ' Measured that afternoon on the launch route, with the shell visible and
    ' enabled:
    '
    '     48544  SHOWN  main window          (shown without activation)
    '     49091  GONE   'Connecting'
    '     49092  FOCUS  [explorer] 'win-x64 - File Explorer'
    '
    ' The operator's screen reader began announcing File Explorer. Whatever
    ' the window manager's reason - and the same close on the menu route, where
    ' the shell had held the foreground earlier in its life, lands correctly -
    ' a fix that depends on that fallback is a fix that depends on the thing
    ' that just failed. So the hand-over is made explicitly, here, and the
    ' owner rule is kept as the belt behind it.
    '
    ' Why HERE and on THIS thread: SetForegroundWindow is honoured for a
    ' thread whose process owns the current foreground window, and at this
    ' moment that is us - this window is the foreground, and this is its
    ' thread. No AttachThreadInput, no retries; the ordinary call is enough.
    ' Radios.WindowActivation.EnsureForeground is the wrong tool: it stands
    ' down when the foreground is already ours, which is exactly this case.
    ' And it runs before Close() has done anything, so the transition the
    ' screen reader sees is one: this window to the shell. When this window
    ' is then destroyed it is no longer the foreground and nothing moves.
    '
    ' Not when the foreground is elsewhere. If the operator Alt-Tabbed away
    ' during the connect and the reclaim timer stood down for a sign-in or a
    ' modal, they are where they chose to be; closing must not drag them back.

    Private Sub HandForegroundToOwner()
        If Not IsHandleCreated Then Return

        ' The foreground first (repair 1): with it elsewhere, this close moves
        ' nothing, owner or not, and the line below says only what it knows.
        Dim foreground = GetForegroundWindow()
        If foreground <> Handle Then
            Tracing.TraceLine($"ConnectingForm: closing without the foreground (it is on 0x{foreground.ToInt64():X}); leaving it where it is", TraceLevel.Info)
            Return
        End If

        If _ownerHandle = IntPtr.Zero Then
            ' Said, because silence here read on the bench as a hand-over that
            ' had happened. This window holds the foreground and has no owner
            ' to hand it to, so Windows chooses the next window itself.
            Tracing.TraceLine("ConnectingForm: closing with no owner while holding the foreground - Windows chooses where the foreground goes", TraceLevel.Warning)
            Return
        End If

        If Not IsWindowVisible(_ownerHandle) Then
            ' The caller's job was to make the successor visible before asking
            ' us to close - see globals.CloseConnectingWindowOntoTheShell. When
            ' it did not, say so: this line in a trace IS the diagnosis of a
            ' foreground that fell to another application.
            Tracing.TraceLine("ConnectingForm: owner is not visible at close - the foreground will fall wherever Windows puts it", TraceLevel.Warning)
            Return
        End If

        ' A disabled owner is fine: a modal of ours is up over the shell, and
        ' the shell's own WM_ACTIVATE handler (#538) passes activation on to
        ' its enabled popup. Traced so the hop is legible if it ever is not.
        Dim ownerEnabled = IsWindowEnabled(_ownerHandle)
        Dim handed = SetForegroundWindow(_ownerHandle)
        Tracing.TraceLine(
            If(handed,
               $"ConnectingForm: foreground handed to the owner before closing (owner enabled={ownerEnabled})",
               $"ConnectingForm: SetForegroundWindow(owner) refused (owner enabled={ownerEnabled}); relying on ownership at destroy"),
            If(handed, TraceLevel.Info, TraceLevel.Warning))
    End Sub

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function GetForegroundWindow() As IntPtr
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function SetForegroundWindow(hWnd As IntPtr) As <System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)> Boolean
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function IsWindowVisible(hWnd As IntPtr) As <System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)> Boolean
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function IsWindowEnabled(hWnd As IntPtr) As <System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)> Boolean
    End Function

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        StopTimers()
        ' However the connect ended, the phase line still queued is about a
        ' wait that no longer exists. Whatever speaks next - the connected
        ' summary, or the reason it failed - must not have it rescued behind
        ' it (#503). ProgressVoice.Stop covers this only while a wait voice
        ' was actually running; the last phase line needs saying explicitly.
        Try
            Radios.ScreenReaderOutput.Supersede(Radios.Speech.SpeechSubject.Progress,
                "the connect window closing")
        Catch
        End Try
        If _profiler IsNot Nothing AndAlso _profilerHandler IsNot Nothing Then
            Try
                RemoveHandler _profiler.EventRecorded, _profilerHandler
            Catch
            End Try
        End If
        MyBase.OnFormClosed(e)
    End Sub

    Private Sub RequestCancel(announcement As String)
        If _cancelHandled Then Return
        _cancelHandled = True

        ' The cancel is decided before anything is said (#1405, #1436, repair
        ' round 8, Codex's re-check of round 7): it said "cancelled" first and
        ' asked afterwards, so an Escape that lost to the open's commit was
        ' told it had cancelled a connection that then opened. Escape, the X,
        ' Alt+F4, the slow prompt's No and the five-minute ceiling all come
        ' here. A window with no connect behind it has nothing to lose to.
        Dim won As Boolean = True
        If _cancelCallback IsNot Nothing Then
            Try
                won = _cancelCallback.Invoke()
            Catch ex As Exception
                Tracing.TraceLine("ConnectingForm: cancel callback threw: " & ex.Message, TraceLevel.Error)
                won = False
            End Try
        End If
        If Not won Then
            ' The open was already committed: the radio stays open and its own
            ' connected sentence follows. Nothing about a cancel is said, and
            ' the window closes when the open does, as it always has.
            _cancelHandled = False
            Tracing.TraceLine("ConnectingForm: the cancel lost to the open's commit; the radio stays open and nothing about a cancel is said",
                              TraceLevel.Info)
            Return
        End If
        StopTimers()

        ' A connect's window does NOT say it (#1453). Measured 2026-12-20 with
        ' NVDA at IO level: "Connection attempt cancelled" reached the reader at
        ' 58.414, the main window's title was announced 253 ms later as this
        ' window closed onto it, and that window change flushed the sentence;
        ' the operator heard Home and nothing about the cancel. So the sentence
        ' is handed to the connect briefing under this window's attempt, and
        ' said by Home's landing once this window is gone (its thread reports
        ' that when its message loop ends) and Home holds the foreground and
        ' keyboard focus. A late cancel of an attempt that is no longer current
        ' is refused there, and nothing is said.
        '
        ' A SmartLink account pass's window (no cancel callback) still says it
        ' itself, as before: it closes onto the picker, and no landing there
        ' would carry it.
        Try
            If _cancelCallback IsNot Nothing AndAlso _landingAttempt IsNot Nothing Then
                Radios.ConnectBriefing.Current.CarryToLanding(_landingAttempt, announcement, VerbosityLevel.Critical,
                    Radios.Speech.SpeechSubject.ConnectCancelled)
            Else
                Radios.ScreenReaderOutput.Speak(announcement, VerbosityLevel.Critical, True)
            End If
        Catch
        End Try

        UpdateStatus(Radios.Lexicon.Get("connect.connecting.cancel_status", ("announcement", announcement)))

        ' Give Start() a moment to observe the flag and exit, then close.
        ' Start polls every 25 ms, so 250 ms is comfortably enough; the
        ' openTheRadio failure path will also call CloseForm if we're slower.
        '
        ' But not while the window has no owner. On the route where the shell
        ' is shown mid-connect, the shell adopts this window about 750 ms in;
        ' closed before that, the window had nobody to hand the foreground to,
        ' and it fell to whatever was behind the app. A cancelled window with
        ' no owner stays up, saying it was cancelled, until the shell adopts
        ' it or the ceiling passes (Radios.ConnectingCancelClose).
        Dim cancelledAt = Environment.TickCount64
        Dim waitingForOwner = False
        Dim closeTimer = New System.Windows.Forms.Timer() With {.Interval = Radios.ConnectingCancelClose.FirstLookMs}
        AddHandler closeTimer.Tick, Sub(s, e2)
                                        If IsDisposed Then
                                            closeTimer.Stop()
                                            closeTimer.Dispose()
                                            Return
                                        End If
                                        Dim waited = Environment.TickCount64 - cancelledAt
                                        ' Owned AND shown: a handle alone says nothing
                                        ' about whether the owner can take the foreground.
                                        Dim owned = _ownerHandle <> IntPtr.Zero AndAlso IsWindowVisible(_ownerHandle)
                                        If Not Radios.ConnectingCancelClose.CloseNow(_ownerExpected, owned, waited, _routeClosesIt) Then
                                            If Not waitingForOwner Then
                                                waitingForOwner = True
                                                closeTimer.Interval = Radios.ConnectingCancelClose.RecheckMs
                                                Tracing.TraceLine("ConnectingForm: cancelled before the shell owns this window; holding it until the shell does, so the close lands on the shell", TraceLevel.Info)
                                            End If
                                            Return
                                        End If
                                        If waitingForOwner Then
                                            Tracing.TraceLine(If(owned,
                                                $"ConnectingForm: the shell owns this window {waited} ms after the cancel; closing onto it",
                                                $"ConnectingForm: no owner {waited} ms after the cancel; closing anyway"),
                                                If(owned, TraceLevel.Info, TraceLevel.Warning))
                                        End If
                                        closeTimer.Stop()
                                        closeTimer.Dispose()
                                        _cancelCloseDue = True
                                        Try : Close() : Catch : End Try
                                    End Sub
        closeTimer.Start()
    End Sub

    ''' <summary>
    ''' Everything that is running on a clock, stopped. The one funnel every
    ''' exit already goes through — CloseForm, OnFormClosed and RequestCancel —
    ''' which is why the progress heartbeat is stopped here rather than at three
    ''' call sites that would each have to remember.
    ''' </summary>
    Private Sub StopTimers()
        Try : _focusTimer?.Stop() : Catch : End Try
        Try : _escalationTimer?.Stop() : Catch : End Try
        Try : _autoCancelTimer?.Stop() : Catch : End Try
        Try : _openingLineTimer?.Stop() : Catch : End Try
        StopWaitVoice("connecting window finished")
    End Sub

    ' ── 60 s escalation ───────────────────────────────────────────────────

    Private Sub OnEscalationTick(sender As Object, e As EventArgs)
        If _cancelHandled OrElse IsDisposed Then Return
        If _escalationActive Then Return ' Already showing an escalation dialog.
        _escalationActive = True

        ' Nothing reassuring should be spoken over a question. The heartbeat is
        ' answering "is this still happening"; the prompt about to appear asks
        ' the operator to decide whether it should be, and the two talking at
        ' once would make the decision harder rather than easier.
        StopWaitVoice("escalation prompt open")

        Try
            Dim diagnostic = BuildDiagnosticMessage()
            Dim prompt = Radios.Lexicon.Get("connect.connecting.slow_prompt",
                                            ("diagnostic", diagnostic), ("newline", Environment.NewLine))

            ' Critical-level speech so the user hears the prompt even at off
            ' verbosity. Then show a modal MessageBox owned by us so it
            ' inherits topmost.
            Try
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.connecting.slow_speech"), VerbosityLevel.Critical, True)
            Catch
            End Try

            Dim result = MessageBox.Show(Me, prompt, Radios.Lexicon.Get("connect.connecting.slow_title"),
                                         MessageBoxButtons.YesNo,
                                         MessageBoxIcon.Question,
                                         MessageBoxDefaultButton.Button1)
            If result = DialogResult.No Then
                ' Equivalent to Escape: cancel.
                RequestCancel(Radios.Lexicon.Get("connect.connecting.cancelled"))
                Return
            End If

            ' Keep waiting — restart the 60 s clock for the next escalation, and
            ' put the heartbeat back. The operator has just said they want this
            ' to continue, which makes "is it still going" their live question
            ' again.
            Try
                _escalationTimer.Stop()
                _escalationTimer.Start()
            Catch
            End Try
            ArmWaitVoice(_armedVoice)
        Finally
            _escalationActive = False
        End Try
    End Sub

    Private Function BuildDiagnosticMessage() As String
        ' Pull the most informative recent ConnectionProfiler event and render
        ' a friendly description. Pairs with project_trace_persistence_design.md
        ' (same diagnostic surface, different rendering target).
        If _profiler Is Nothing Then
            Return Radios.Lexicon.Get("connect.connecting.diag_default", ("radioName", _radioName))
        End If

        Try
            Dim events = _profiler.GetEvents()
            If events Is Nothing OrElse events.Count = 0 Then
                Return Radios.Lexicon.Get("connect.connecting.diag_default", ("radioName", _radioName))
            End If

            ' Walk events in reverse for the most informative recent one.
            For i = events.Count - 1 To 0 Step -1
                Dim ev = events(i)
                Select Case ev.Event
                    Case "start_grace_abort", "start_early_abort"
                        Return Radios.Lexicon.Get("connect.connecting.diag_grace_abort", ("radioName", _radioName))
                    Case "station_name_timeout"
                        Return Radios.Lexicon.Get("connect.connecting.diag_station_name_timeout", ("radioName", _radioName))
                    Case "start_connection_lost"
                        Return Radios.Lexicon.Get("connect.connecting.diag_connection_lost", ("radioName", _radioName))
                    Case "start_station_name_wait_begin"
                        Return Radios.Lexicon.Get("connect.connecting.diag_station_name_wait", ("radioName", _radioName))
                    Case "start_antenna_available"
                        Return Radios.Lexicon.Get("connect.connecting.diag_antenna_available", ("radioName", _radioName))
                    Case "start_slices_available"
                        Return Radios.Lexicon.Get("connect.connecting.diag_slices_available", ("radioName", _radioName))
                    Case "connect_call_end"
                        Return Radios.Lexicon.Get("connect.connecting.diag_call_end", ("radioName", _radioName))
                    Case "connect_call_begin"
                        Return Radios.Lexicon.Get("connect.connecting.diag_default", ("radioName", _radioName))
                End Select
            Next

            Return Radios.Lexicon.Get("connect.connecting.diag_default", ("radioName", _radioName))
        Catch ex As Exception
            Tracing.TraceLine("ConnectingForm: BuildDiagnosticMessage threw: " & ex.Message, TraceLevel.Warning)
            Return Radios.Lexicon.Get("connect.connecting.diag_default", ("radioName", _radioName))
        End Try
    End Function

    ' ── 5-minute auto-cancel ceiling ──────────────────────────────────────

    Private Sub OnAutoCancelTick(sender As Object, e As EventArgs)
        If _cancelHandled OrElse IsDisposed Then Return
        Tracing.TraceLine("ConnectingForm: 5-minute auto-cancel ceiling reached", TraceLevel.Warning)
        Try
            Radios.ConnectionProfiler.Current?.RecordEvent("auto_cancel_ceiling_reached", Nothing)
        Catch
        End Try
        RequestCancel(Radios.Lexicon.Get("connect.connecting.timed_out"))
    End Sub

End Class
