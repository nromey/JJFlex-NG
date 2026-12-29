Imports System.Net
Imports System.Security.Authentication
Imports System.Windows.Forms
Imports Radios

Namespace My
    ''' <summary>
    ''' Application-level events and initialization helpers.
    ''' The My.Application framework is preserved for My.* namespace compatibility.
    '''
    ''' Architecture: ShellForm (WinForms) hosts WPF MainWindow content via ElementHost.
    ''' ShellForm owns the HWND, taskbar entry, and message loop.
    ''' ElementHost provides keyboard routing and screen reader bridging.
    ''' </summary>
    Partial Friend Class MyApplication
        ''' <summary>
        ''' The WPF main content — hosted inside ShellForm via ElementHost.
        ''' </summary>
        Friend Shared WpfMainWindow As JJFlexWpf.MainWindow

        ''' <summary>
        ''' The WinForms shell form — created in Startup, used as MainForm.
        ''' </summary>
        Friend Shared TheShellForm As ShellForm

        ''' <summary>
        ''' The fact store's issuer, handed to this composition root once by
        ''' ApplicationFacts.Start. Held here, not published, because it is the
        ''' authority to declare owners and open observation scopes: a producer
        ''' must receive its own publishing endpoint from here, never fetch the
        ''' issuer and register itself. Nothing publishes facts yet on this base.
        ''' </summary>
        Friend Shared FactIssuer As Radios.Facts.FactAuthorityRegistry

        ''' <summary>
        ''' The operator's last tuning steps, kept (#346 J2): made at startup and
        ''' handed to the window (Settings with no radio), wired to
        ''' FreqOutHandlers.SaveStepSizes in FreqOutHandlersWireCallback, flushed
        ''' at an operator switch and at shutdown.
        ''' </summary>
        Private Shared _stepMemory As JJFlexWpf.StepSizeMemory

        ''' <summary>
        ''' What the update manifest testing lever did at start-up, held until
        ''' the diagnostic log is open, or Nothing when there is nothing to say.
        ''' </summary>
        Private Shared _testManifestTraceLine As String

        ''' <summary>
        ''' Where the updater's own stores went at start-up on a run isolated by
        ''' JJFLEX_CONFIG_DIR, held until the diagnostic log is open, or Nothing
        ''' on an ordinary run.
        ''' </summary>
        Private Shared _updaterStoresTraceLine As String

        Private Sub MyApplication_Startup(sender As Object, e As ApplicationServices.StartupEventArgs) Handles Me.Startup
            ' The Startup thread IS the UI thread: this same thread goes on to
            ' create ShellForm and run the message loop. Record its identity
            ' before anything can connect, so RunConnectPhaseOffUiThread can
            ' recognise the UI thread even while there is no message loop to
            ' infer it from — which is the whole of startup, including the
            ' first connect. Inferring it from Application.MessageLoop is what
            ' ran the 2026-08-29 startup connect inline and froze the app for
            ' three 45-second station-name waits (#402).
            UiThreadId = Environment.CurrentManagedThreadId

            ' Take the framework's DefaultTraceListener out of Trace.Listeners
            ' before anything can write a line. Its only output is
            ' OutputDebugStringW, which nobody reads unless a debugger is
            ' attached - and which waits up to 10,000 ms on DBWIN_BUFFER_READY
            ' when a debug monitor has registered and stopped servicing the
            ' buffer. That is #434: a launch where every single trace line cost
            ' exactly ten seconds, so the main window was about 85 minutes away
            ' and never appeared. JJTrace's own static constructor does this
            ' too; the explicit call is here because other assemblies call
            ' System.Diagnostics.Trace.WriteLine directly and this is the first
            ' line of the process.
            JJTrace.Tracing.DetachDefaultListener()

            ' Initialize native library resolver FIRST (the runtimes\win-x64\native DLLs)
            NativeLoader.Initialize()
            Radios.ComputerRecorder.Install(New Radios.ComputerFlacRecorder(
                Function(path) JJFlexWpf.RecordingPlayer.Play(path),
                Sub() JJFlexWpf.RecordingPlayer.Stop(),
                Function() JJFlexWpf.RecordingPlayer.IsPlaying))
            ' Recorded QSOs lists the files Save As writes too; this reads their lengths.
            JJFlexWpf.RecordedQsoMedia.Install()

            ' Enforce a modern TLS floor for all outbound HTTPS/TLS traffic in the app domain.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 Or SecurityProtocolType.Tls13

            ' Enable global crash capture and reporting.
            AddHandler System.Windows.Forms.Application.ThreadException, AddressOf CrashReporter.OnThreadException
            AddHandler AppDomain.CurrentDomain.UnhandledException, AddressOf CrashReporter.OnUnhandledException

            ' #171 silent verification channel - set the render/record switches
            ' BEFORE any output subsystem initializes, because ScreenReaderOutput
            ' and EarconPlayer both consult RenderEnabled to decide whether to
            ' bring up Prism and open audio devices at all. Two independent
            ' switches, deliberately not a mode: render off alone is the fast
            ' automated path (nothing sounds, nothing steals the operator's
            ' screen reader); record on alone transcribes exactly what a human
            ' hears; both together give a "that sounded wrong" report its event
            ' stream. The parse itself lives in ParseStartupSwitches - one
            ' source of truth, because Application.Designer.vb also parses at
            ' construction time to exempt render-off instances from
            ' single-instance forwarding. Configure writes the session-start
            ' marker the instant the transcript opens - a reader treats a
            ' transcript without that marker as a broken instrument, never as
            ' "no output".
            Dim outputSwitches = Radios.OutputChannelRecorder.ParseStartupSwitches(e.CommandLine)

            ' The operator can also ask for a transcript from Settings >
            ' Diagnostics, for when they can reproduce a problem with what the
            ' app SAID. Read here rather than in GetConfigInfo because that runs
            ' after the main window loads, which is far too late — the greeting,
            ' the whole connect walk and any startup complaint would be missing
            ' from the very transcript somebody is collecting to explain them.
            '
            ' Readable this early only because RadioConfig.AppDataRoot resolves
            ' from the environment rather than from startup state.
            '
            ' OR, never AND: a --record switch or JJFLEX_RECORD=1 already won,
            ' and a saved preference must never be able to silence a harness.
            Try
                If Not outputSwitches.Record Then
                    outputSwitches.Record =
                        Radios.DiagnosticsConfig.Load(Radios.RadioConfig.AppDataRoot).RecordSpokenOutput
                End If
            Catch ex As Exception
                ' A transcript is a diagnostic aid. Failing to read the
                ' preference must never stop the app from starting.
                JJTrace.Tracing.TraceLine("Startup: could not read RecordSpokenOutput: " & ex.Message,
                                  TraceLevel.Warning)
            End Try

            Radios.OutputChannelRecorder.Configure(outputSwitches.Render, outputSwitches.Record, outputSwitches.RecordPath)

            ' Start the fact store BEFORE speech: the information owed to the
            ' operator has to have somewhere to go before anything can fail to be
            ' said. It takes this writer's lease under the settings root, loads
            ' released history, and writes in the background. A failure here
            ' never stops the application - the store stays in memory and the
            ' failure is a row on the undelivered-details list.
            Try
                FactIssuer = Radios.Facts.ApplicationFacts.Start(Radios.RadioConfig.AppDataRoot)
            Catch ex As Exception
                JJTrace.Tracing.TraceLine("Startup: the fact store could not start: " & ex.Message,
                                  TraceLevel.Warning)
            End Try

            ' The update manifest testing lever, a testing mechanism like
            ' JJFLEX_CONFIG_DIR: never a setting, never shown, never a feature.
            ' Read ONLY on a run whose settings tree JJFLEX_CONFIG_DIR moved and
            ' that move was accepted; an ordinary run never reads the variable.
            ' Applied here, before any window can start an update check; its
            ' line is traced once the diagnostic log is open, below.
            '
            ' Behind the same gate, and FIRST, the updater's own stores follow
            ' the throwaway tree: its preferences (update-settings.json, saved
            ' after every successful manifest fetch) and its install-hash cache.
            ' The updater does not reference Radios, so it built both from the
            ' system folders, and an isolated run whose fetch succeeded would
            ' have written the operator's live settings folder. First, so a
            ' failure here leaves the lever unapplied rather than pointing a run
            ' at a manifest that succeeds while the stores still sit in the live
            ' folders. Nothing reads or saves the updater's settings before
            ' this: every caller is a window, a menu or the launch check, all
            ' after start-up.
            Try
                If Radios.LocalDataRoot.RunRelocatedByConfigDir Then
                    _updaterStoresTraceLine = JJFlexUpdater.UpdaterStoreRoots.ApplyRelocatedRoots(
                        Radios.RadioConfig.AppDataRoot, Radios.LocalDataRoot.Folder, True)
                    _testManifestTraceLine = JJFlexUpdater.UpdaterEndpoints.ApplyTestAppManifestUrl(
                        Environment.GetEnvironmentVariable(JJFlexUpdater.UpdaterEndpoints.TestAppManifestUrlVariable),
                        True)
                End If
            Catch ex As Exception
                _testManifestTraceLine = "Updater: the testing manifest lever failed and was not applied: " & ex.Message
            End Try

            ' Initialize screen reader output (Prism) for accessibility announcements.
            Radios.ScreenReaderOutput.Initialize()

            ' Put the operator's saved verbosity in force BEFORE anything is
            ' spoken. The full audio config is not applied until MainWindow
            ' exists, which is after connect - so without this, every word of
            ' startup came out at the Chatty default however the setting was
            ' left. Verbosity is the one setting that has to be live before the
            ' first utterance, because it decides whether there is one.
            JJFlexWpf.AudioOutputConfig.ApplySpeechVerbosityEarly()

            ' A "warn before a recording on the radio is overwritten" choice
            ' made in Settings before any radio connected waits in the audio
            ' settings across a restart, for the first radio that connects
            ' (#999 round 3). Wired before Settings can open or a radio connect.
            JJFlexWpf.AudioOutputConfig.KeepPendingSliceOverwriteWarningAcrossRestarts()

            ' Greet at launch, which is where a greeting belongs. The arrival
            ' announcement at Home is a separate message saying where you landed
            ' and in which tuning mode - see MainWindow.SpeakWelcome.
            '
            ' Queued, so the connect dialog announcing itself lands behind this
            ' rather than cutting it off. Before the intent enum existed there
            ' was no way to express that, which is why the old single message
            ' carried a 2-second sleep instead.
            Radios.ScreenReaderOutput.SpeakGreeting()

            ' Give the launch wait a voice. Measured 2026-08-24 from three
            ' consecutive speech transcripts: 5.6, 6.0 and 6.0 seconds between
            ' this greeting and the first word about radios, with nothing said
            ' in between. Six seconds of silence is indistinguishable from a
            ' hang, and a blind operator has no filling window to watch.
            '
            ' Stopped by DiscoveringRadiosWindow when it announces itself, and
            ' by the auto-connect path, which are the two ways this wait ends.
            ' It also has its own ceiling, so neither of them failing to call
            ' Stop can leave it talking.
            '
            ' ONE wording at every verbosity, and it is the lexicon's (#551).
            ' Noel, 2026-09-02: "rather than saying 'looking for radios on the
            ' network' or 'discovering radios' say just something like
            ' 'searching for radios' period, no need to say all the other
            ' stuff." Sprint 44 applied that to connect.json and to the search
            ' window's caption, and a grep for the fixed copies read as done.
            ' These lines were literals in VB and kept the old words for four
            ' more days - the transcript of 2026-09-05 had "Starting up,
            ' looking for radios on your network" as the second thing said at
            ' every launch. Reaching them through the store is what stops a
            ' ruling landing in one language and not the other.
            '
            ' The Chatty slot is left empty on purpose: Chatty exists to say
            ' MORE about what is being waited on, and the ruling is that there
            ' is nothing more worth saying here.
            Radios.ProgressVoice.Start(
                "startup discovery",
                Radios.Lexicon.Get("connect.discovery.searching"),
                Nothing,
                Radios.Lexicon.Get("connect.discovery.still_searching"),
                Nothing)

            ' Initialize NAudio-based earcon player for UI sound effects.
            ' Traced with elapsed time: this and the two after it sit inside
            ' the measured launch gap and none of them said anything about how
            ' long they took, which is why the six seconds could be measured
            ' but not attributed. See task #215.
            Dim phaseClock = Stopwatch.StartNew()
            JJFlexWpf.EarconPlayer.Initialize()
            JJTrace.Tracing.TraceLine($"Startup phase: EarconPlayer.Initialize took {phaseClock.ElapsedMilliseconds} ms", TraceLevel.Info)

            ' #321 - if prism.dll did not load we have NO speech, and until now
            ' the app said so only in the trace, on Help > About and in crash
            ' bundles. All three are things you read; the operator this fires
            ' for is a blind operator whose application has just gone silent.
            '
            ' Two channels, and each does a different job. The earcon does not
            ' touch the speech stack at all, so it survives whatever broke - it
            ' is the alarm, and it sounds here, at once. The dialog is the
            ' explanation, and it is genuinely reachable: the operator's screen
            ' reader is NOT the broken part, so NVDA or JAWS reads an ordinary
            ' Windows dialog through the platform exactly as it always does.
            '
            ' The dialog waits for GetConfigInfo to open the diagnostic log,
            ' because it sends the operator there (#1591). Our own window is made
            ' by then but not shown, so nothing of ours can sit on top of it -
            ' which is the trap #331 records on the connect path.
            SoundSpeechFailureAlarmIfNeeded()
            DiagnosticLogOpened = AddressOf ShowSpeechFailureBoxIfNeeded

            ' Initialize compiled help file launcher.
            phaseClock.Restart()
            JJFlexWpf.HelpLauncher.Initialize()
            JJTrace.Tracing.TraceLine($"Startup phase: HelpLauncher.Initialize took {phaseClock.ElapsedMilliseconds} ms", TraceLevel.Info)

            ' Purge connection profiles older than 7 days.
            phaseClock.Restart()
            Radios.ConnectionProfiler.PurgeOldProfiles()
            JJTrace.Tracing.TraceLine($"Startup phase: PurgeOldProfiles took {phaseClock.ElapsedMilliseconds} ms", TraceLevel.Info)

            ' ── Create the ShellForm and get the WPF content ───────────────
            ' We create ShellForm here (before OnCreateMainForm) so we can wire
            ' callbacks. OnCreateMainForm will use the same instance.
            phaseClock.Restart()
            TheShellForm = New ShellForm()
            WpfMainWindow = TheShellForm.WpfContent
            JJTrace.Tracing.TraceLine($"Startup phase: ShellForm + WPF content took {phaseClock.ElapsedMilliseconds} ms", TraceLevel.Info)

            ' Every WPF dialog is owned by the shell - decided here, not guessed
            ' from the process's window list (Sprint 45 Track A; the reasoning
            ' is on JJFlexDialog.OwnerHandleProvider). Zero until the shell has
            ' a window, and a dialog constructed before then is simply unowned,
            ' which is what it was before too.
            Dim shell = TheShellForm
            JJFlexWpf.JJFlexDialog.OwnerHandleProvider = Function() shell.NativeHandle

            ' Wire WPF dispatcher exception capture. WPF runs inside ElementHost
            ' so there is no System.Windows.Application.Current to subscribe to;
            ' we attach to the WpfMainWindow's Dispatcher instead. Without this,
            ' WPF dispatcher exceptions (event handlers, Dispatcher.BeginInvoke
            ' callbacks, deferred work) would fall through to the AppDomain
            ' handler and terminate the process. With it, we save the crash and
            ' set e.Handled = True so the app stays alive — same soft-recover
            ' behaviour as the WinForms ThreadException handler above.
            AddHandler WpfMainWindow.Dispatcher.UnhandledException, AddressOf CrashReporter.OnDispatcherUnhandledException

            ' Wire scan timer tick to dispatch between linear and memory scan.
            AddHandler WpfMainWindow.ScanTimerTick,
                Sub(s, args)
                    ' A tick writes only to the radio its scan was started on
                    ' (#1364, repair round 1). The timer is the window's and
                    ' outlives the radio; with none, or another one since, the
                    ' scan stops here instead of tuning it or throwing.
                    If Not ScanMayTouchNow() Then
                        JJTrace.Tracing.TraceLine("scan tick: the radio this scan was started on is gone; the scan stops", TraceLevel.Info)
                        scan.StopScan()
                        Return
                    End If
                    If scanstate = scans.linear Then
                        scan.ScanTimer_Tick(s, args)
                    Else
                        MemoryScan.ScanTimer_Tick(s, args)
                    End If
                End Sub

            ' Wire exit callback so RequestShutdown can trigger VB-side shutdown.
            ' A scan, running or paused, ends when its radio's connection falls
            ' (#1364, repair round 2), not only on a deliberate disconnect.
            WpfMainWindow.ConnectionFellCallback =
                Sub()
                    If scanstate <> scans.none Then
                        JJTrace.Tracing.TraceLine("scan: its radio's connection fell; the scan stops", TraceLevel.Info)
                        scan.StopScan()
                    End If
                End Sub

            WpfMainWindow.AppExitCallback = AddressOf ExitApplication
            ' The exit questions alone, so an in-app update can ask them before
            ' it launches anything (#1204, repair 1).
            WpfMainWindow.ExitQuestionsCallback = AddressOf AskExitQuestions

            ' Wire "Connect to Radio" callback for menu item.
            WpfMainWindow.SelectRadioCallback = AddressOf SelectRadio

            ' Wire close callback so Exit menu item can close the ShellForm.
            WpfMainWindow.CloseShellCallback = Sub() TheShellForm.Close()

            ' Wire Connection Test results callback (Sprint 15.5)
            WpfMainWindow.ShowTestResultsCallback = AddressOf ShowTestResults

            ' CW message manager (#329). CWText is created when the current
            ' operator is set, so it can be Nothing here and the menu handler
            ' has to cope - which it does by saying so rather than by doing
            ' nothing, since a menu item that silently declines is the defect
            ' this whole finding is about.
            WpfMainWindow.ManageCWMessagesCallback =
                Sub()
                    If CWText Is Nothing Then
                        Radios.ScreenReaderOutput.Speak(
                            Radios.Lexicon.Get("settings.cw.no_operator_for_messages"),
                            Radios.VerbosityLevel.Critical, interrupt:=True)
                        Return
                    End If
                    CWText.Manage()
                End Sub

            ' #346 J2: the operator's last tuning steps. Made HERE, before
            ' InitializeApplication starts the first connect, so the steps are
            ' kept with or without a radio (#346 repair one, Codex B1: with no
            ' radio there are no FreqOutHandlers, so Settings reads and writes
            ' the steps on the operator's record through the window, and the
            ' next connect loads them). Debounced on the UI thread: the record
            ' in memory changes at once, its file a moment after the steps stop
            ' changing, so a key-repeat walk does not write the operator record
            ' on every repeat. The record is captured when the step changes,
            ' and a record an Operators dialog edit has since replaced is not
            ' written (that edit already saved the steps, through the copy).
            _stepMemory = New JJFlexWpf.StepSizeMemory(
                Function() CurrentOp,
                Sub(record, coarse, fine)
                    Dim op = DirectCast(record, PersonalData.personal_v1)
                    op.CoarseTuneStep = coarse
                    op.FineTuneStep = fine
                End Sub,
                Sub(record)
                    Dim op = DirectCast(record, PersonalData.personal_v1)
                    If Operators IsNot Nothing AndAlso Operators.ops IsNot Nothing AndAlso Operators.ops.Contains(op) Then
                        Operators.Write(op)
                    End If
                End Sub,
                Function(record)
                    Dim op = DirectCast(record, PersonalData.personal_v1)
                    Return (op.CoarseTuneStep, op.FineTuneStep)
                End Function,
                Sub(record, coarseList, fineList)
                    Dim op = DirectCast(record, PersonalData.personal_v1)
                    op.CoarseStepList = coarseList
                    op.FineStepList = fineList
                End Sub)
            WpfMainWindow.StepMemory = _stepMemory

            ' #346 part two: the operator's own step lists FEED the one table
            ' the ladder keys, the S picker and Settings read. Asked at every
            ' read, so the operator now current is always the one used, with or
            ' without a radio; Nothing means the starting list.
            Radios.TuningSteps.OperatorCoarse =
                Function() As IReadOnlyList(Of Integer)
                    Return If(CurrentOp Is Nothing, Nothing, CurrentOp.CoarseStepList)
                End Function
            Radios.TuningSteps.OperatorFine =
                Function() As IReadOnlyList(Of Integer)
                    Return If(CurrentOp Is Nothing, Nothing, CurrentOp.FineStepList)
                End Function

            ' Run VB-side initialization (moved from Form1_Load).
            ' Note: MigrateConfigFiles runs inside InitializeApplication before openTheRadio
            ' so auto-connect can find renamed config files.
            InitializeApplication()
            If _updaterStoresTraceLine IsNot Nothing Then
                JJTrace.Tracing.TraceLine(_updaterStoresTraceLine, TraceLevel.Warning)
            End If
            If _testManifestTraceLine IsNot Nothing Then
                JJTrace.Tracing.TraceLine(_testManifestTraceLine, TraceLevel.Warning)
            End If

            ' #517 repair two: an operator switch makes the accessibility
            ' choices the new operator's, read from and saved to the new
            ' operator's file, with or without a radio. Without this, Settings
            ' showed the previous operator's choices until the next connect and
            ' saved the new operator's choice into the previous operator's file.
            ' Through the one operator-change mechanism (#1072), registered
            ' after the startup module's own followers.
            Radios.OperatorChange.Follow("accessibility choices",
                Sub(op)
                    If Not op.HasOperator Then Return
                    Radios.AccessibilityConfig.FollowOperator(op.ConfigDirectory, op.OperatorName)
                End Sub)

            ' The PTT tab's settings held for a radio that is on (#1072): time
            ' limits, band memory and frequency units follow the operator too.
            Radios.OperatorChange.Follow("PTT settings",
                Sub(op)
                    If WpfMainWindow IsNot Nothing Then WpfMainWindow.FollowOperatorPttConfig()
                End Sub)

            ' Wire DoCommandHandler AFTER GetConfigInfo (which creates Commands).
            WpfMainWindow.DoCommandHandler = AddressOf Commands.DoCommand

            ' Wire Speak Status / Status Dialog callbacks for menu items.
            WpfMainWindow.SpeakStatusCallback = Sub()
                Dim kt = Commands.Lookup(CommandValues.SpeakStatus)
                If kt IsNot Nothing AndAlso kt.Handler IsNot Nothing Then kt.Handler.Invoke()
            End Sub
            WpfMainWindow.ShowStatusDialogCallback = Sub()
                Dim kt = Commands.Lookup(CommandValues.ShowStatusDialog)
                If kt IsNot Nothing AndAlso kt.Handler IsNot Nothing Then kt.Handler.Invoke()
            End Sub

            ' Wire audio device callback for NativeMenuBar Audio menu.
            WpfMainWindow.AudioSetupCallback = AddressOf GetNewAudioDevices
            ' Settings' Audio tab opens the same picker and needs the same path,
            ' with or without a radio connected. globals owns this string; hand
            ' it over rather than letting the WPF side rebuild it from parts.
            WpfMainWindow.AudioDevicesFilePath = AudioDevicesFile

            ' Wire the operator manager for the Radio menu (QB Track A stub
            ' audit). Same Lister-over-Operators surface the app raises at
            ' first run when no operator exists; the Operators.ConfigEvent
            ' handler picks up any operator change the dialog makes.
            WpfMainWindow.ShowOperatorsCallback = Sub()
                If Operators Is Nothing Then
                    Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.startup.operators_not_loaded"), Radios.VerbosityLevel.Critical, True)
                    Return
                End If
                Lister.TheList = Operators
                Lister.ShowDialog()
            End Sub

            ' QB Track H (2026-08-07): the legacy ShowKeysDialog/SetupKeysDialog
            ' callbacks (GetKeyActionsCallback / GetAvailableActionsCallback) are
            ' retired with the dialogs. The Keys surface reads the registry
            ' directly through KeyCommandsRef.
            WpfMainWindow.KeyCommandsRef = Commands

            WpfMainWindow.GetCommandFinderItemsCallback = Function()
                Dim result = New List(Of JJFlexWpf.Dialogs.CommandFinderItem)
                Dim currentKeys = Commands.CurrentKeys()
                JJTrace.Tracing.TraceLine($"CommandFinder: KeyTable has {Commands.KeyTable.Length} entries, CurrentKeys returned {currentKeys.Length} entries", TraceLevel.Info)
                For Each kt In currentKeys
                    result.Add(New JJFlexWpf.Dialogs.CommandFinderItem With {
                        .Description = kt.HelpText,
                        .KeyDisplay = KeyString(kt.KeyDef.Key),
                        .Scope = kt.Scope.ToString(),
                        .Group = kt.Group.ToString(),
                        .MenuText = kt.MenuText,
                        .Keywords = kt.Keywords,
                        .Tag = kt.KeyDef.Id
                    })
                Next
                JJTrace.Tracing.TraceLine($"CommandFinder: {result.Count} key commands loaded", TraceLevel.Info)
                ' Informational rows (field keys, universal Home keys, filter
                ' chords, leader commands, PTT, and the TX-slice / power /
                ' antenna door rows) come from the KeyInventory table — the
                ' same data that drives the '?' handler, per-field help, and
                ' the key manifest. QB Track H (2026-08-07): the hand-built
                ' list that lived here had drifted from the real handlers.
                ' QB Track L: Track I's four inline door rows moved into
                ' KeyInventory.FinderDoors.
                result.AddRange(JJFlexWpf.KeyInventory.CommandFinderItems())
                Return result
            End Function

            WpfMainWindow.ExecuteCommandCallback = Sub(tag)
                If TypeOf tag Is CommandValues Then
                    Dim cmdId = DirectCast(tag, CommandValues)
                    Dim kt = Commands.Lookup(cmdId)
                    If kt IsNot Nothing AndAlso kt.Handler IsNot Nothing Then
                        ' Radio-scope commands need a connected radio.
                        ' Without one, announce "no radio connected" instead of letting
                        ' the handler go silent. Global scope works without a radio by
                        ' definition; Logging scope has its own upstream guard.
                        ' RunsWithoutRadio opt-out: a small locked list of commands
                        ' (SetFreq, ShowMemory) work meaningfully with no radio; for
                        ' those, fall through to the handler.
                        If RigControl Is Nothing AndAlso
                           Not kt.RunsWithoutRadio AndAlso
                           kt.Scope = Radios.KeyScope.Radio Then
                            Radios.ScreenReaderOutput.SpeakNoRadioConnected(kt.ShortActionLabel)
                            Return
                        End If

                        Commands.CommandId = cmdId
                        Try
                            kt.Handler()
                        Catch ex As Exception
                            JJTrace.Tracing.TraceLine("ExecuteCommand:" & ex.Message, TraceLevel.Error)
                        End Try
                    End If
                End If
            End Sub

            ' Wire auto-connect callbacks — needs CurrentOp from InitializeApplication.
            WpfMainWindow.IsAutoConnectEnabled = Function()
                If CurrentOp Is Nothing Then Return False
                Dim opName = PersonalData.UniqueOpName(CurrentOp)
                Dim config = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                Return config.GlobalAutoConnectEnabled
            End Function

            WpfMainWindow.GetAutoConnectRadioName = Function() As String
                If CurrentOp Is Nothing Then Return Nothing
                Dim opName = PersonalData.UniqueOpName(CurrentOp)
                Dim config = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                If config.Enabled AndAlso Not String.IsNullOrEmpty(config.RadioSerial) Then
                    Return config.RadioName
                End If
                Return Nothing
            End Function

            WpfMainWindow.SetAutoConnectEnabled = Sub(enabled As Boolean)
                If CurrentOp Is Nothing Then Return
                Dim opName = PersonalData.UniqueOpName(CurrentOp)
                Dim config = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                config.GlobalAutoConnectEnabled = enabled
                config.Save(BaseConfigDir, opName)
            End Sub

            WpfMainWindow.ClearAutoConnectRadio = Sub()
                If CurrentOp Is Nothing Then Return
                Dim opName = PersonalData.UniqueOpName(CurrentOp)
                Dim config = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                config.ClearAutoConnectRadio()
                config.Save(BaseConfigDir, opName)
            End Sub

            ' Wire FreqOutHandlers delegates for VB.NET globals access (Sprint 12).
            ' These are wired after InitializeApplication so RigControl is available.
            WpfMainWindow.FreqOutHandlersWireCallback = Sub(handlers)
                handlers.GetSplitVFOs = Function() SplitVFOs
                handlers.SetSplitVFOs = Sub(v) SplitVFOs = v
                handlers.GetShowXmitFrequency = Function() ShowXMITFrequency
                handlers.SetShowXmitFrequency = Sub(v) ShowXMITFrequency = v
                ' GetMemoryMode / SetMemoryMode removed with AdjustVFO (#357).
                ' The only writer was a key handler no keystroke could reach,
                ' and the global they wrote to had no reader anywhere.
                handlers.GetRXFrequency = Function() RXFrequency
                handlers.SetRXFrequency = Sub(v) RXFrequency = v
                ' These lambdas access RigControl at call time (module variable),
                ' so they work even if RigControl is Nothing when wired.
                handlers.FormatFreq = Function(s) RigControl.Callouts.FormatFreq(ULong.Parse(s))
                handlers.FreqInt64 = Function(s) RigControl.Callouts.FormatFreqForRadio(s)

                ' Wire band memory and license config (Sprint 17 Track C).
                handlers.GetConfigDirectory = Function() BaseConfigDir

                ' Per-radio store root: the authoritative assignment lives in
                ' GetConfigInfo (true startup) — this wiring runs only after a
                ' radio window opens, which is too late for connect-time reads
                ' (learned live 2026-08-06). Kept here as harmless redundancy.
                Radios.RadioConfig.BaseDirectory = BaseConfigDir
                handlers.GetOperatorName = Function()
                    If CurrentOp IsNot Nothing Then
                        Return PersonalData.UniqueOpName(CurrentOp)
                    End If
                    Return "default"
                End Function
                ' The per-operator stores Home holds: the filter presets (wired to
                ' both FreqOutHandlers, for Alt+[/] preset cycling, and
                ' NativeMenuBar, for the menu), band memory and the license.
                ' Loaded here for the operator in use, and again on every
                ' operator change through the one mechanism (#1072): until then
                ' they were read once, when Home first wired, so after Radio,
                ' Operators the previous operator's band memory and license were
                ' saved into the new operator's files.
                Dim loadHomeOperatorStores As Action =
                    Sub()
                        If CurrentOp Is Nothing Then Return
                        Dim opName = PersonalData.UniqueOpName(CurrentOp)
                        ' #49 family: a corrupt filter preset file is sidelined by
                        ' Load (never overwritten by the next save) and announced,
                        ' instead of silently becoming the defaults.
                        Dim corruptPath As String = Nothing
                        Dim presets = Radios.FilterPresets.Load(BaseConfigDir & "\Radios", opName, corruptPath)
                        If corruptPath IsNot Nothing Then
                            Radios.ScreenReaderOutput.Speak(
                                Radios.Lexicon.Get("connect.startup.filter_presets_corrupt",
                                                   ("fileName", IO.Path.GetFileName(corruptPath))),
                                Radios.VerbosityLevel.Critical)
                        End If
                        handlers.FilterPresets = presets
                        WpfMainWindow.SetNativeMenuFilterPresetsCallback?.Invoke(presets)

                        handlers.BandMem = Radios.BandMemory.Load(BaseConfigDir, opName)
                        ' The license from the ONE file Settings saves (#1072 repair):
                        ' the per-radio settings folder, as OpenParms.ConfigDirectory.
                        ' Home used to read, test and seed a copy at the settings
                        ' root instead, so a choice made in Settings came back as
                        ' that copy's defaults after a switch or a restart. An older
                        ' root copy alone is still read; neither file is deleted.
                        Dim isFirstRun As Boolean
                        handlers.License = Radios.LicenseConfig.LoadOrCarry(
                            BaseConfigDir & "\Radios", BaseConfigDir, opName, isFirstRun)
                        If isFirstRun Then
                            ' First run: save defaults and prompt user to set license class
                            handlers.License.Save(BaseConfigDir & "\Radios", opName)
                            Radios.ScreenReaderOutput.Speak(
                                Radios.Lexicon.Get("connect.startup.first_run_license"))
                        End If
                    End Sub
                loadHomeOperatorStores()
                Radios.OperatorChange.Follow("Home's filter presets, band memory and license",
                    Sub(op) loadHomeOperatorStores())

                If CurrentOp IsNot Nothing Then
                    Dim opName = PersonalData.UniqueOpName(CurrentOp)

                    ' Sprint 28 Phase 1 — load per-operator accessibility preferences
                    ' (double-tap tolerance today; future sprints may add more).
                    ' Load sets AccessibilityConfig.Current as a side effect; UI-layer
                    ' consumers read the static Current property directly rather than
                    ' threading the config through their call chains.
                    Radios.AccessibilityConfig.Load(BaseConfigDir, opName)
                End If

                ' #346 J2 (Noel, 2026-11-09 20:38): the step last chosen, by any
                ' route, is the step you start with next time, on every radio.
                ' Loaded BEFORE SaveStepSizes is wired, because ApplyStepSizes
                ' always invokes it: so the load cannot save.
                If CurrentOp IsNot Nothing Then
                    handlers.ApplyStepSizes(CurrentOp.CoarseTuneStep, CurrentOp.FineTuneStep, speak:=False)
                End If
                ' The memory made at startup, above InitializeApplication.
                handlers.SaveStepSizes = AddressOf _stepMemory.Note

                ' An operator switch (or an edit) writes the pending step to its
                ' own operator's file first, then loads the steps of the operator
                ' now current, with SaveStepSizes unwired for the load. Through
                ' the one operator-change mechanism (#1072).
                Radios.OperatorChange.Follow("tuning steps",
                    Sub(op)
                        _stepMemory?.Flush()
                        If CurrentOp Is Nothing Then Return
                        Dim save = handlers.SaveStepSizes
                        handlers.SaveStepSizes = Nothing
                        Try
                            handlers.ApplyStepSizes(CurrentOp.CoarseTuneStep, CurrentOp.FineTuneStep, speak:=False)
                        Finally
                            handlers.SaveStepSizes = save
                        End Try
                    End Sub)
            End Sub
        End Sub

        ''' <summary>
        ''' #321 — tell the operator, through a channel that does not depend on
        ''' the broken one, that the application has no speech this session.
        '''
        ''' The decision itself lives in
        ''' <see cref="Radios.Speech.SpeechFailureAlert"/> so it can be tested;
        ''' this and the box below are only the two acts of telling. Nothing here
        ''' may throw: a failure to REPORT a startup failure must not become a
        ''' second one.
        '''
        ''' The alarm is the only earcon in the app that ignores the mute
        ''' switches — see SpeechUnavailableAlarm. It plays while the rest of the
        ''' program is still being made, so the sound arrives before the silence
        ''' has to be interpreted.
        ''' </summary>
        Private Sub SoundSpeechFailureAlarmIfNeeded()
            Try
                If Radios.Speech.SpeechFailureAlert.ShouldAlert(
                        Radios.OutputChannelRecorder.RenderEnabled,
                        Radios.ScreenReaderOutput.IsAvailable) Then JJFlexWpf.EarconPlayer.SpeechUnavailableAlarm()
            Catch ex As Exception
                JJTrace.Tracing.TraceLine(
                    "Speech failure alarm could not sound: " & ex.Message, TraceLevel.Error)
            End Try
        End Sub

        ''' <summary>
        ''' The explanation, once the diagnostic log is open (or is known to be
        ''' switched off), which already says why there is no speech. A screen
        ''' reader started since the alarm may have given the program its voice:
        ''' then there is nothing to explain.
        ''' </summary>
        Private Sub ShowSpeechFailureBoxIfNeeded()
            Try
                If Not Radios.Speech.SpeechFailureAlert.ShouldAlert(
                        Radios.OutputChannelRecorder.RenderEnabled,
                        Radios.ScreenReaderOutput.IsAvailable) Then Return

                JJTrace.Tracing.TraceLine(Radios.Speech.SpeechFailureAlert.TraceLine,
                                          TraceLevel.Error)

                ' Ownerless on purpose: our own window is not shown yet, which is
                ' precisely what keeps this from ending up underneath it.
                MessageBox.Show(Radios.Speech.SpeechFailureAlert.AlertMessage(
                                    Radios.ScreenReaderOutput.WhyNoSpeech, JJTrace.Tracing.TraceFile IsNot Nothing),
                                Radios.Speech.SpeechFailureAlert.AlertTitle,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning)
            Catch ex As Exception
                JJTrace.Tracing.TraceLine(
                    "ShowSpeechFailureBoxIfNeeded failed: " & ex.Message, TraceLevel.Error)
            End Try
        End Sub

        Private Sub MyApplication_Shutdown(sender As Object, e As System.EventArgs) Handles Me.Shutdown
            ' From here on, a failure is still traced but never opens a window.
            ' A modal fighting a teardown is how an app ends up with no exit path
            ' at all, and teardown is exactly when late failures arrive.
            JJFlexWpf.DiagnosticOffer.BeginShutdown()
            ' #346 J2: the operator's last tuning steps, saved at close.
            Try
                _stepMemory?.Flush()
            Catch ex As Exception
                JJTrace.Tracing.TraceLine("Shutdown: tuning step save threw: " & ex.Message)
            End Try
            ' Permanent teardown telemetry (Sprint 32 merge fix). A field report of
            ' "no CW goodbye" is undiagnosable after the fact without knowing which
            ' guard condition held and what else was sounding — the 2026-08-19
            ' report turned out to be a mis-attributed Alt+F4, which only this
            ' trace can distinguish from a real suppression next time.
            JJTrace.Tracing.TraceLine(
                "Shutdown: farewell guard — CwNotificationsEnabled=" &
                Radios.ScreenReaderOutput.CwNotificationsEnabled.ToString() &
                ", PlayCwSK wired=" & (Radios.ScreenReaderOutput.PlayCwSK IsNot Nothing).ToString() &
                ", SkAlreadyPlayedThisSession=" & Radios.ScreenReaderOutput.SkAlreadyPlayedThisSession.ToString() &
                ", AtuProgressToneRunning=" & JJFlexWpf.EarconPlayer.IsATUProgressEarconRunning.ToString() &
                ", BenchToneRunning=" & JJFlexWpf.EarconPlayer.IsBenchToneRunning.ToString())
            ' Play SK prosign on app close. The wait is DERIVED from the farewell
            ' about to be sent -- FlexBase.SkFarewellWaitMs() asks the CW side how
            ' long this string takes at this speed, then clamps it. It was a flat
            ' 5 seconds until #143, chosen for exactly the right case (the richer
            ' "73 de JJF SK" at speed >= 25 WPM) and short for it by about a
            ' second. Roughly 10-15 WPM and 25-31 WPM were being truncated; 20,
            ' which is what Noel runs, fits comfortably, which is why nobody saw
            ' it. Both SK paths call the same method so they cannot drift.
            ' Skip if FlexBase.Disconnect already played SK during this session —
            ' otherwise the user hears 73 twice when exiting from a connected state
            ' (Disconnect path → SK once, then Shutdown → SK again).
            If Radios.ScreenReaderOutput.CwNotificationsEnabled AndAlso
               Radios.ScreenReaderOutput.PlayCwSK IsNot Nothing AndAlso
               Not Radios.ScreenReaderOutput.SkAlreadyPlayedThisSession Then
                Try
                    Dim swFarewell = System.Diagnostics.Stopwatch.StartNew()
                    Dim waitMs = Radios.FlexBase.SkFarewellWaitMs()
                    Dim finished = Radios.ScreenReaderOutput.PlayCwSK.Invoke().Wait(waitMs)
                    JJTrace.Tracing.TraceLine(
                        "Shutdown: farewell " & If(finished, "completed", "TIMED OUT") &
                        " after " & swFarewell.ElapsedMilliseconds.ToString() &
                        "ms of " & waitMs.ToString() & "ms allowed")
                Catch ex As Exception
                    ' Swallowing this silently is how a suppressed farewell became
                    ' undiagnosable; trace it, still never open a window.
                    JJTrace.Tracing.TraceLine("Shutdown: farewell threw: " & ex.ToString())
                End Try
            Else
                JJTrace.Tracing.TraceLine("Shutdown: farewell skipped by guard")
            End If
            ' Shut down meter sonification engine.
            JJFlexWpf.MeterToneEngine.Shutdown()
            ' Clean up NAudio earcon player.
            JJFlexWpf.EarconPlayer.Dispose()
            ' Clean up screen reader resources.
            Radios.ScreenReaderOutput.Shutdown()
            ' The fact store's bounded final flush: one write attempt, then the
            ' lease is released. A failed flush leaves the explicit unsaved
            ' state; it never delays exit beyond that one attempt.
            Try
                Radios.Facts.ApplicationFacts.Shutdown()
            Catch ex As Exception
                JJTrace.Tracing.TraceLine("Shutdown: fact store flush threw: " & ex.Message)
            End Try
            ' Seal the output transcript (session-end marker). Last of the
            ' output teardown on purpose: the CW farewell and any final speech
            ' above still land in the transcript. A transcript that ends
            ' without this marker means the app crashed or was killed - every
            ' line before it is still valid, each was flushed as written.
            Radios.OutputChannelRecorder.Close()
            ' Belt-and-suspenders archive: if ExitApplication wasn't reached (e.g.
            ' shutdown via WPF route that bypasses Form-side Closing handlers), the
            ' session is still active here. Idempotent by construction now — both
            ' hooks share one shutdown operation, so the second one is answered
            ' with the first one's ticket rather than archiving again.
            FinalizeTraceForShutdown(JJTrace.TraceSessionOutcome.CleanExit, "MyApplication_Shutdown event")
        End Sub
    End Class
End Namespace
