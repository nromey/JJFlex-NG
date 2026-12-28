Imports System.Windows.Forms.Integration

''' <summary>
''' WinForms shell that hosts the WPF MainWindow content via ElementHost.
'''
''' This is the My.Application MainForm — it owns the HWND, the taskbar entry,
''' Alt+Tab presence, and the message loop. The WPF UserControl fills the entire
''' client area via a docked ElementHost, which provides:
'''   - Keyboard routing (IKeyboardInputSink) — Tab, arrows, Alt+F4 all work
'''   - Screen reader bridging (UI Automation ↔ MSAA)
'''   - Focus management between WinForms and WPF
'''
''' The menu bar is a native Win32 HMENU (via NativeMenuBar P/Invoke), NOT a
''' WinForms MenuStrip. Native menus use ROLE_SYSTEM_MENUBAR / ROLE_SYSTEM_MENUITEM
''' so JAWS/NVDA navigate them correctly without "collapsed/expanded" noise.
''' Windows handles Alt/F10 → menu activation automatically via DefWindowProc.
''' </summary>
Public Class ShellForm
    Inherits System.Windows.Forms.Form

    Private _elementHost As ElementHost
    Friend WpfContent As JJFlexWpf.MainWindow
    Private _nativeMenu As JJFlexWpf.NativeMenuBar

    Private Const WM_ENTERMENULOOP As Integer = &H211
    Private Const WM_EXITMENULOOP As Integer = &H212
    Private _inNativeMenuLoop As Boolean = False

    Public Sub New()
        Me.Text = "JJ Flexible Radio Access"
        Me.Width = 800
        Me.Height = 600
        Me.MinimumSize = New System.Drawing.Size(640, 400)
        Me.StartPosition = FormStartPosition.CenterScreen

        ' Create ElementHost filling the entire client area
        ' (native HMENU lives in the non-client area, doesn't need DockPanel space)
        _elementHost = New ElementHost()
        _elementHost.Dock = DockStyle.Fill
        ' The host had no accessible name, so whenever focus rested on it — a
        ' dialog closing with nothing inside the WPF surface taking focus —
        ' screen readers announced a bare "pane" (#349). The focus-return path
        ' now lands somewhere named and says so; this is the backstop for any
        ' moment focus still passes through the host itself.
        _elementHost.AccessibleName = "JJ Flexible Radio Access"
        _elementHost.AccessibleRole = AccessibleRole.Client
        Me.Controls.Add(_elementHost)

        ' #709 item 3: the speech trace names what was seen near a cancel it
        ' did not make (a key, a focus move). Diagnostic only.
        JJFlexWpf.SpeechCancelWitnessFeed.Install()

        ' Create WPF content and host it
        WpfContent = New JJFlexWpf.MainWindow()
        _elementHost.Child = WpfContent

        ' Build native Win32 menus (attached to HWND in HandleCreated)
        _nativeMenu = New JJFlexWpf.NativeMenuBar(WpfContent)
        WpfContent.MenuModeCallback = Sub(mode) _nativeMenu.ApplyUIMode(mode)
        WpfContent.RebuildMenuCallback = Sub() _nativeMenu.RebuildCurrentMenu()
        WpfContent.SetNativeMenuFilterPresetsCallback = Sub(presets) _nativeMenu.FilterPresets = presets
        WpfContent.OpenSettingsCallback = Sub(tab) _nativeMenu.OpenSettings(tab)
    End Sub

    ' ── The shell's handle, as a plain value ───────────────────────────────
    '
    ' Sprint 45 Track A. Two kinds of caller need the shell's HWND and cannot
    ' take it from Control.Handle: the Connecting window, which runs on its own
    ' thread and is to be Win32-OWNED by the shell (Handle refuses cross-thread
    ' reads under a debugger, and a form's Owner property refuses cross-thread
    ' forms outright); and every WPF dialog, through
    ' JJFlexDialog.OwnerHandleProvider. An IntPtr captured here is safe to read
    ' from anywhere, and it is Zero exactly when the shell has no window yet -
    ' which on the launch route is the whole of the front door.
    Private _nativeHandle As IntPtr

    Friend ReadOnly Property NativeHandle As IntPtr
        Get
            Return _nativeHandle
        End Get
    End Property

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        _nativeHandle = Me.Handle
        ' Now that we have an HWND, attach the native menu bar
        _nativeMenu.AttachTo(Me.Handle)
    End Sub

    Protected Overrides Sub OnHandleDestroyed(e As EventArgs)
        _nativeHandle = IntPtr.Zero
        MyBase.OnHandleDestroyed(e)
    End Sub

    ' ── Showing the shell without taking the foreground ────────────────────
    '
    ' The shell is first shown MID-CONNECT, so that error dialogs raised
    ' during Start() have a parent and can be announced. Until Sprint 45
    ' Track A that was Show() followed by Activate(), and a 60 ms trace of a
    ' connect on 2026-09-05 shows the cost: the shell took the foreground from
    ' the Connecting window the instant it appeared, Connecting's reclaim
    ' timer took it back 158 ms later, and the screen reader announced "JJ
    ' Flexible window" into the middle of the connect narration, flushing it.
    ' Visible by design; grabbing by accident. WinForms consults
    ' ShowWithoutActivation inside Show(), so it is a flag held for exactly
    ' that call.
    Private _showWithoutActivation As Boolean

    Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
        Get
            Return _showWithoutActivation
        End Get
    End Property

    ''' <summary>
    ''' Show the shell without making it the foreground window. Used when a
    ''' window of ours is already in front of the operator and must stay there.
    ''' </summary>
    Friend Sub ShowWithoutActivating()
        _showWithoutActivation = True
        Try
            Show()
        Finally
            _showWithoutActivation = False
        End Try
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        SpeakWelcomeDelayed()
    End Sub

    Private Async Sub SpeakWelcomeDelayed()
        ' Short settle only. This USED to be a 2-second sleep whose comment said
        ' it was waiting for NVDA to finish its own focus announcements before
        ' speaking - which is a queue, hand-rolled, because the application had
        ' no way to say "queue this". It now does: the arrival announcement is
        ' SpeechIntent.Queue and lands behind whatever the screen reader is
        ' saying, however long that takes.
        '
        ' A fixed sleep was always wrong in both directions - too long on a fast
        ' machine, too short on a slow one. What remains is a brief yield so the
        ' window has finished settling before we move focus to FreqOut.
        Await Task.Delay(250)
        ' Task.Delay can resume on a thread pool thread when the SynchronizationContext
        ' isn't captured (WinForms+WPF hybrid). Marshal back to UI thread explicitly
        ' since SpeakWelcome calls WPF Focus() which requires STA.
        If Me.InvokeRequired Then
            Me.BeginInvoke(Sub() WpfContent.SpeakWelcome())
        Else
            WpfContent.SpeakWelcome()
        End If
    End Sub

    Private Const WM_SYSCOMMAND As Integer = &H112
    Private Const SC_KEYMENU As Integer = &HF100

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function PostMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As Boolean
    End Function

    ' #538 - reaching a modal that Alt+Tab cannot see. See WndProc below.
    Private Const WM_ACTIVATE As Integer = &H6
    Private Const WA_INACTIVE As Integer = 0
    Private Const GW_ENABLEDPOPUP As UInteger = 6

    ' #550 - the focus goes straight into WPF, never through the host. See
    ' RouteFocusStraightToWpf below.
    Private Const WM_SETFOCUS As Integer = &H7
    Private Const WM_ACTIVATEAPP As Integer = &H1C

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function GetFocus() As IntPtr
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function SetFocus(hWnd As IntPtr) As IntPtr
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function IsChild(hWndParent As IntPtr, hWnd As IntPtr) As <System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)> Boolean
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function GetWindow(hWnd As IntPtr, uCmd As UInteger) As IntPtr
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function SetForegroundWindow(hWnd As IntPtr) As Boolean
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function IsWindowEnabled(hWnd As IntPtr) As Boolean
    End Function

    ''' <summary>
    ''' Route keys through DoCommandHandler BEFORE native menu processes them.
    ''' BUG-010 fix: Alt+Letter hotkeys in Logging Mode go to DoCommand.
    ''' For Alt+letter combos NOT registered as commands, explicitly activate
    ''' the native Win32 menu via WM_SYSCOMMAND (ElementHost eats WM_SYSCHAR).
    ''' </summary>
    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        ' #583 evidence, diagnostic only. The key-ownership design (2026-09-20)
        ' needs the ORDER in which the shell, the native menu and the WPF field
        ' see Alt-then-Down, and nothing on this route was traced. One tag,
        ' KEYROUTE, across all five sites so a capture greps to the sequence.
        JJTrace.Tracing.TraceLine("KEYROUTE shell.ProcessCmdKey key=" & keyData.ToString() &
                          " msg=0x" & msg.Msg.ToString("X") &
                          " inMenuLoop=" & _inNativeMenuLoop.ToString())
        Radios.Speech.SpeechCancelWitness.Shared.Note(Radios.Speech.SpeechCancelWitness.EventKind.Key, keyData.ToString())

        ' Any key outlives a pending late reply, such as the Slice menu's mode
        ' sentence (#1117, repair round 3). Keys inside the native menu belong
        ' to the menu, not to a later action.
        If Not _inNativeMenuLoop Then WpfContent?.NoteOperatorKey()

        ' Let DoCommandHandler try first (scope-aware key routing)
        If WpfContent?.DoCommandHandler IsNot Nothing Then
            ' Bit 30 is the previous key state in WM_KEYDOWN and WM_SYSKEYDOWN.
            Dim repeated = (msg.LParam.ToInt64() And &H40000000L) <> 0
            If WpfContent.WithKeyRepeat(repeated, Function() WpfContent.DoCommandHandler(keyData)) Then
                JJTrace.Tracing.TraceLine("KEYROUTE shell.ProcessCmdKey key=" & keyData.ToString() & " CLAIMED by DoCommandHandler")
                Return True
            End If
        End If

        ' If this is an Alt+letter key (no Ctrl, no Shift) and DoCommand didn't handle it,
        ' explicitly activate the native Win32 HMENU accelerator.
        ' WPF ElementHost intercepts WM_SYSCHAR so returning False doesn't work —
        ' we must post WM_SYSCOMMAND with SC_KEYMENU to trigger the menu.
        Dim isAltOnly = ((keyData And Keys.Alt) = Keys.Alt) AndAlso
                        ((keyData And Keys.Control) <> Keys.Control) AndAlso
                        ((keyData And Keys.Shift) <> Keys.Shift)
        If isAltOnly Then
            Dim letter = keyData And Keys.KeyCode
            If letter >= Keys.A AndAlso letter <= Keys.Z Then
                ' Post SC_KEYMENU with the letter character to activate the menu accelerator
                Dim ch As Integer = Asc(Chr(letter).ToString().ToLower()(0))
                PostMessage(Me.Handle, WM_SYSCOMMAND, New IntPtr(SC_KEYMENU), New IntPtr(ch))
                Return True
            End If
        End If

        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    ' ── The focus goes straight into WPF, never through the host ───────────
    '
    ' #550. Every time this window is activated - a connect finishing, Alt+Tab
    ' back to it - the operator heard four things where two were due: the
    ' window title, "Home, frequency and VFO", then "JJ Flexible Radio Access",
    ' then "Home, frequency and VFO" again. The register read the second title
    ' as the caption being rewritten with the callsign removed. The NVDA IO
    ' transcript of 2026-09-05 says otherwise: that utterance carries no
    ' 'window' role and 'is foreground obj False'. It is a FOCUS event, on an
    ' object named "JJ Flexible Radio Access" - which is the ElementHost,
    ' given that name in #349 so that focus RESTING on it would no longer be
    ' announced as a bare "pane". The same extra line appears in the transcript
    ' at 20:00:34 and 20:33:07, on plain activations with no connect anywhere
    ' near them, so it is the shell's activation and nothing about connect.
    '
    ' The path is three HWNDs. Windows activates this form and gives it the
    ' keyboard focus; WinForms hands the focus on to its ActiveControl, the
    ' host; the host hands it into WPF, whose HwndSource restores it to the
    ' field that last had it. Each hop is a focus event and the screen reader
    ' reports each one it can name. The host is a hop, and a hop with a name
    ' is a hop that gets read out. Unnaming it brings "pane" back (#349).
    '
    ' So the hop is removed rather than silenced: when this form is activated,
    ' or receives the focus from outside itself, the focus is put DIRECTLY on
    ' WPF's own HWND before WinForms acts. WinForms' hand-off
    ' (ContainerControl.FocusActiveControlInternal) asks GetFocus first and
    ' stands down when the focus is already inside the active control - and
    ' WPF's HWND is a child of the host's, so it now is. WPF restores the
    ' field on its own WM_SETFOCUS exactly as it did when the host forwarded
    ' to it (HwndSource.RestoreFocusMode is Auto). What the reader has to
    ' report is one window and one field.
    '
    ' Not while a modal has this window disabled: the #538 handler is passing
    ' activation on to the popup, and the focus does not belong in here.
    '
    ' VERIFIED BY EAR, NOT BY BUILD. This was written from the transcript and
    ' the WinForms source without a press, on a machine where launching the
    ' app is forbidden mid-session. The check is: connect, Alt+Tab away and
    ' back, Escape out of a menu - and count what is said each time.
    Private Sub RouteFocusStraightToWpf()
        If WpfContent Is Nothing OrElse Not Me.IsHandleCreated Then Return
        If Not IsWindowEnabled(Me.Handle) Then Return

        Dim source = TryCast(System.Windows.PresentationSource.FromVisual(WpfContent),
                             System.Windows.Interop.HwndSource)
        If source Is Nothing OrElse source.IsDisposed OrElse source.Handle = IntPtr.Zero Then Return

        Dim current = GetFocus()
        If current = source.Handle Then Return
        If current <> IntPtr.Zero AndAlso IsChild(source.Handle, current) Then Return

        SetFocus(source.Handle)
    End Sub

    ''' <summary>
    ''' Handle WM_COMMAND from native Win32 menus, and return focus to WPF
    ''' content when the menu loop exits (Escape or item selected).
    ''' </summary>
    Protected Overrides Sub WndProc(ByRef m As Message)
        ' #538 - HAND ACTIVATION ON TO THE MODAL. Alt+Tab gives the foreground
        ' to THIS window even while a dialog owns input, and Windows does not
        ' pass it along. Measured 2026-09-05 with a foreground watcher: the
        ' foreground landed on this hwnd with enabled=False and stayed there
        ' for the rest of the sample, while 'Select Radio' - the only enabled
        ' window in the process - never received it once. What the operator
        ' gets is the window title read out, no reachable menu bar, and nothing
        ' that responds, because every control here is disabled by design while
        ' a modal is up. It reads exactly like a hang and is not one.
        '
        ' Why this was invisible to the focus watchdog (#529) and to
        ' StrandedFocusSentinel: both ask "does a FOREIGN window hold our
        ' foreground". Here the answer is no - JJ Flexible holds it, with the
        ' wrong window of its own. Their world model is us-versus-them and this
        ' failure is us-but-the-wrong-us, so both correctly did nothing while
        ' the operator was stuck. That is why it outlived a sprint aimed at
        ' focus.
        '
        ' Me.Enabled is NOT the test. WPF's ShowDialog disables the owner
        ' through Win32 EnableWindow, which never reaches the WinForms managed
        ' property, so Me.Enabled still reads True while the HWND is disabled.
        ' Ask the window itself.
        '
        ' GW_ENABLEDPOPUP asks precisely the right question - "the enabled
        ' popup this window owns" - so there is no enumeration and no guessing
        ' which dialog sits on top of which when several are stacked.
        If m.Msg = WM_ACTIVATE AndAlso (m.WParam.ToInt64() And &HFFFF) <> WA_INACTIVE Then
            If Not IsWindowEnabled(Me.Handle) Then
                Dim popup = GetWindow(Me.Handle, GW_ENABLEDPOPUP)
                If popup <> IntPtr.Zero AndAlso popup <> Me.Handle Then
                    MyBase.WndProc(m)
                    ' Deferred for the same reason the menu-loop focus restore
                    ' below is: moving the foreground from inside WndProc
                    ' re-enters the activation path we are standing in.
                    If Me.IsHandleCreated Then
                        Me.BeginInvoke(Sub() SetForegroundWindow(popup))
                    End If
                    Return
                End If
            End If

            ' #550 - BEFORE the base handler, which is where WinForms would
            ' otherwise hand the focus to the host. See RouteFocusStraightToWpf.
            RouteFocusStraightToWpf()

            ' #1453 repair 3 - a cancelled connect's sentence that waited
            ' because the operator was in another program is tried again now
            ' that Home's window is back in front. Deferred, like the modal
            ' hand-on above; it does nothing when no sentence is owed.
            If WpfContent IsNot Nothing AndAlso Me.IsHandleCreated Then
                Me.BeginInvoke(Sub() WpfContent.ShellCameToTheFront())
            End If
        End If

        ' #693 repair round - FOCUS LEFT FOR ANOTHER PROGRAM. WM_ACTIVATEAPP goes
        ' to every top-level window of ours, whichever of them was active, so
        ' this one place sees the app as a whole lose the foreground - and NOT a
        ' move between our own windows, which is still inside JJ Flexible. A JJ
        ' key layer still waiting for its next key must not outlive that: it
        ' would claim a key pressed when the operator comes back, long after
        ' they left it. See KeyCommands.ApplicationDeactivated.
        If m.Msg = WM_ACTIVATEAPP AndAlso m.WParam = IntPtr.Zero Then
            JJFlexWpf.KeyCommands.ApplicationDeactivated()
            ' #709 item 3: another program took the foreground, which
            ' cancels a screen reader's speech; the speech trace names it.
            Radios.Speech.SpeechCancelWitness.Shared.Note(
                Radios.Speech.SpeechCancelWitness.EventKind.ApplicationDeactivated, Nothing)
        End If

        ' #550 - the other order Windows can use: activate first, then send
        ' this form a WM_SETFOCUS because nothing inside it held the focus yet.
        ' Only when the focus is arriving from OUTSIDE our content - WParam is
        ' the window losing it - because a move from one of our own children
        ' onto the form itself was somebody's deliberate act, not a hop.
        If m.Msg = WM_SETFOCUS Then
            Dim losing = m.WParam
            If losing = IntPtr.Zero OrElse Not IsChild(Me.Handle, losing) Then
                RouteFocusStraightToWpf()
            End If
        End If

        ' #583 evidence, diagnostic only: WM_MENUSELECT (0x11F) says which item
        ' is highlighted and whether a popup is open, and WM_SYSCOMMAND with
        ' SC_KEYMENU is Alt actually asking for the menu. Together with the
        ' enter/exit lines below they bracket the "bar selected, popup not yet
        ' open" interval the design suspects.
        If m.Msg = &H11F Then
            JJTrace.Tracing.TraceLine("KEYROUTE shell.WM_MENUSELECT wParam=0x" & m.WParam.ToInt64().ToString("X") &
                              " hMenu=0x" & m.LParam.ToInt64().ToString("X"))
        ElseIf m.Msg = WM_SYSCOMMAND AndAlso (m.WParam.ToInt64() And &HFFF0) = SC_KEYMENU Then
            JJTrace.Tracing.TraceLine("KEYROUTE shell.WM_SYSCOMMAND SC_KEYMENU char=" & m.LParam.ToInt64().ToString())
            ' #778: a bare Alt or F10 asks for the menu bar here, with no key for
            ' a JJ key layer to refuse on the way. With a layer open on Home the
            ' layer refuses it and the bar stays shut, as for Alt and a letter.
            If JJFlexWpf.KeyCommands.ALiveLayerRefusesTheMenuBar() Then Return
        End If

        ' Track native menu loop entry/exit for safe focus return.
        If m.Msg = WM_ENTERMENULOOP Then
            _inNativeMenuLoop = True
            JJTrace.Tracing.TraceLine("KEYROUTE shell.WM_ENTERMENULOOP")
            ' A native menu keeps WPF keyboard focus on the Home field it
            ' opened over, so the field brings its name up to date while
            ' the menu holds the reader (ValueFieldControl.ReaderAway).
            JJFlexWpf.Controls.ValueFieldControl.NativeMenuLoopStarted()
        End If

        If m.Msg = WM_EXITMENULOOP AndAlso _inNativeMenuLoop Then
            JJTrace.Tracing.TraceLine("KEYROUTE shell.WM_EXITMENULOOP")
            _inNativeMenuLoop = False
            JJFlexWpf.Controls.ValueFieldControl.NativeMenuLoopEnded()
            MyBase.WndProc(m)
            ' Defer focus restore so it doesn't re-enter during WndProc processing
            BeginInvoke(Sub() _elementHost?.Focus())
            Return
        End If

        ' WM_INITMENUPOPUP: update checkmarks before menu is displayed
        If m.Msg = JJFlexWpf.NativeMenuBar.WM_INITMENUPOPUP Then
            _nativeMenu?.HandleInitMenuPopup(m.WParam)
        End If

        ' WM_COMMAND with LParam=0 means it's from a menu (not a control notification)
        If m.Msg = JJFlexWpf.NativeMenuBar.WM_COMMAND AndAlso m.LParam = IntPtr.Zero Then
            If _nativeMenu IsNot Nothing AndAlso _nativeMenu.HandleWmCommand(m.WParam) Then
                Return
            End If
        End If

        MyBase.WndProc(m)
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        ' Delegate close decision to WPF content (which calls VB-side ExitApplication)
        If Not WpfContent.RequestShutdown() Then
            e.Cancel = True
            Return
        End If

        ' #1453 repair 6: the close is accepted; nothing more is said or watched
        ' for on a cancelled connect's behalf (a no-op when RequestShutdown did it).
        WpfContent.CloseCarriedLanding("the main window is closing")
        _nativeMenu?.Dispose()
        MyBase.OnFormClosing(e)
    End Sub
End Class
