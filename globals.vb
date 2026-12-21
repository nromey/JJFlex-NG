Imports System.Collections
Imports System.Collections.Generic
Imports System.Collections.ObjectModel
'Imports System.Collections.Specialized
'Imports System.Configuration
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Globalization
Imports System.IO.Ports
Imports System.Net
Imports System.Reflection
Imports System.Threading
Imports System.Xml.Serialization
Imports adif
Imports JJCountriesDB
Imports JJArClusterLib
Imports JJFlexControl
Imports JJLogLib
Imports JJPortaudio
Imports JJTrace
Imports JJW2WattMeter
Imports MsgLib
Imports System.Linq
Imports Radios

Module globals
    Public Const CopyRight As String = "Copyright 2013 by J.J. Shaffer"

    ''' <summary>
    ''' UI mode: Classic and Modern are operator preferences; Logging is a
    ''' session-only overlay owned by MainWindow.
    ''' Persisted as an integer in operator XML so adding values never breaks existing files.
    ''' </summary>
    Public Enum UIMode
        Classic = 0
        Modern = 1
        Logging = 2
    End Enum
    ' Lexicon-backed, so these are properties rather than Const — a Const must
    ' be a compile-time literal. Every consumer reads them by name and is
    ' unaffected.
    Friend ReadOnly Property ErrorHdr As String
        Get
            Return Radios.Lexicon.Get("connect.dialog.error_header")
        End Get
    End Property
    Friend ReadOnly Property MessageHdr As String
        Get
            Return Radios.Lexicon.Get("connect.dialog.message_header")
        End Get
    End Property
    Friend ReadOnly Property ExceptionHdr As String
        Get
            Return Radios.Lexicon.Get("connect.dialog.exception_header")
        End Get
    End Property
    Friend ReadOnly Property OnWord As String
        Get
            Return Radios.Lexicon.Get("connect.status.on")
        End Get
    End Property
    Friend ReadOnly Property OffWord As String
        Get
            Return Radios.Lexicon.Get("connect.status.off")
        End Get
    End Property
    Friend ReadOnly Property Running As String
        Get
            Return Radios.Lexicon.Get("connect.status.running")
        End Get
    End Property
    Friend ReadOnly Property Paused As String
        Get
            Return Radios.Lexicon.Get("connect.status.paused")
        End Get
    End Property
    Friend ReadOnly Property NoRig As String
        Get
            Return Radios.Lexicon.Get("connect.radio.no_rig")
        End Get
    End Property
    Friend ReadOnly Property Rebooting As String
        Get
            Return Radios.Lexicon.Get("connect.radio.rebooting")
        End Get
    End Property
    Friend ReadOnly Property mustHaveLog As String
        Get
            Return Radios.Lexicon.Get("logging.log_file.must_be_defined")
        End Get
    End Property
    Friend ReadOnly Property RequiresBrailleDisplay As String
        Get
            Return Radios.Lexicon.Get("connect.session.requires_braille")
        End Get
    End Property
    Friend ReadOnly Property NotValidHost As String
        Get
            Return Radios.Lexicon.Get("connect.session.not_valid_host")
        End Get
    End Property

    ' NOT extracted, and deliberately so — Track F found these declared and
    ' referenced NOWHERE. Putting dead text in the operator-editable store
    ' would advertise wording the program never says.
    Friend Const LockedWord As String = "Locked"
    Friend Const NoneWord As String = "none"
    Friend Const Loaded As String = "loaded"
    Friend Const Loading As String = "loading"
    Friend Const RebootHdr As String = "Reboot"
    Friend Const msgReboot As String = "Reboot the radio?"
    Friend Const NotSupportedForThisRig As String = "This function is not supported on this radio."
    Friend Const NotSupportedForThisInstance As String = "This function is not supported in this situation."
    Friend Const NotSupportedForRemoteRig As String = "This function is not supported on a remote radio."
    Friend Const NoLongerSupported As String = "This function is no longer supported."
    Friend Const NoAudioDevice As String = "No output audio device is configured."

#If 0 Then
    Friend AppSettings As AppSettingsSection
    Friend Function GetConfigValue(key As String) As String
        Dim rv As String
        If (AppSettings IsNot Nothing) AndAlso (AppSettings.Settings(key) IsNot Nothing) Then
            rv = AppSettings.Settings(key).Value
        Else
            rv = vbNullString
        End If
        Return rv
    End Function
#End If

    Friend ProgramInstance As Integer = 0
    Friend BootTrace As Boolean
    Friend ProgramDirectory As String ' This program's directory.
    Friend Commands As JJFlexWpf.KeyCommands
    Friend ContactLog As LogClass
    Friend LookupStation As JJFlexWpf.StationLookupWindow = Nothing
    Friend ClusterScreens As New List(Of ClusterForm)

    Friend Dups As LogDupChecking
    ''' <summary>
    ''' dup checking type
    ''' </summary>
    Friend ReadOnly Property DupType As LogDupChecking.DupTypes
        Get
            If Dups Is Nothing Then
                Return LogDupChecking.DupTypes.none
            Else
                Return Dups.dupType
            End If
        End Get
    End Property
    ''' <summary>
    ''' True if dup checking
    ''' </summary>
    Friend ReadOnly Property isDupChecking As Boolean
        Get
            Return DupType <> LogDupChecking.DupTypes.none
        End Get
    End Property

    Friend FindDialog As Boolean = False

    Friend DirectCW As Boolean = False
    Friend CWText As CWMessages
    Enum WindowIDs
        ReceiveDataOut
        SendDataOut
    End Enum
    Delegate Sub WrtTxt(ByVal TextboxID As WindowIDs, ByVal text As String, ByVal clearFlag As Boolean)
    Friend WriteText As WrtTxt
    Delegate Sub WrtTxtX(ByVal tbid As WindowIDs, ByVal s As String, _
                         ByVal cur As Integer, ByVal c As Boolean)
    Friend WriteTextX As WrtTxtX
    Delegate Sub tbrtn(ByVal tbid As WindowIDs)
    ''' <summary>
    ''' True if ending the program.
    ''' Access with volatile read and write.
    ''' </summary>
    Friend Ending As Boolean = False

    ''' <summary>
    ''' SMeter raw and calibrated values.
    ''' </summary>
    Friend SMeter As Levels

    ' region - Config data stuff.
#Region "config"
    Friend myAssembly As Assembly
    Friend myAssemblyName As AssemblyName
    Friend myVersion As Version
    ''' <summary>
    ''' configuration event types
    ''' </summary>
    Friend Enum ConfigEvents
        OperatorChanged
        RigChanged
    End Enum
    ''' <summary>
    ''' type of the config event argument.
    ''' </summary>
    Friend Class ConfigArgs
        Inherits EventArgs
        Public TheEvent As ConfigEvents
        Public TheData As Object
        ''' <summary>
        ''' define a config event
        ''' </summary>
        ''' <param name="e">the event from ConfigEvents</param>
        ''' <param name="d">Event dependent data</param>
        Public Sub New(ByVal e As ConfigEvents, ByVal d As Object)
            TheEvent = e
            TheData = d
        End Sub
    End Class

    Friend Const ProgramName = "JJ Flexible Radio Access"
    Friend Const InternalName = "JJFlexRadio"
    Friend Const DocName As String = InternalName & "Readme.htm"
    ReadOnly Property reqOpMsgTitle As String
        Get
            Return Radios.Lexicon.Get("connect.startup.require_operator_title")
        End Get
    End Property
    ReadOnly Property reqOpMsg As String
        Get
            Return Radios.Lexicon.Get("connect.startup.require_operator_body", ("newline", vbCrLf))
        End Get
    End Property
    Const noDefaultRigTitle As String = "No default rig"
    Const noDefaultRig As String = _
        "You must define a default rig." & vbCrLf & _
        "Do you wish to define one?"
    Friend MenusLoaded As Boolean
    Friend MemoriesLoaded As Boolean
    Friend BaseConfigDir As String

    ''' <summary>
    ''' True when JJFLEX_CONFIG_DIR moved this run's whole settings tree
    ''' somewhere throwaway. For automated runs and parallel agents, so they
    ''' never touch the operator's live folder.
    ''' </summary>
    ''' <remarks>
    ''' Kept as state rather than re-read, because anything reporting the app's
    ''' condition — the diagnostic log, About, a support conversation — has to
    ''' be able to say "these are not your normal settings." A run quietly using
    ''' someone else's configuration is the failure that looks like success.
    ''' </remarks>
    Friend UsingTemporaryConfigDir As Boolean

    ''' <summary>
    ''' Why an offered JJFLEX_CONFIG_DIR was refused, or Nothing. Held until the
    ''' trace subsystem is up: this is decided before tracing starts, and a
    ''' message written then would go nowhere.
    ''' </summary>
    Friend ConfigDirRefusal As String

    ''' <summary>
    ''' What to say at the START of the next radio-picker session, carried by
    ''' the discovering window's own title.
    '''
    ''' Exists because an utterance made just before a window opens is flushed
    ''' by the screen reader when focus moves. Anything the operator must hear
    ''' across that boundary has to be owned by the window arriving, not spoken
    ''' by the code that opens it.
    ''' </summary>
    Friend PendingDisconnectLead As String = Nothing

    ''' <summary>
    ''' The verdict on a connect attempt that failed, held until the connecting
    ''' window has gone and the shell window is back in front.
    '''
    ''' Same reasoning as <see cref="PendingDisconnectLead"/> and the same
    ''' failure it prevents: an utterance made while a window is closing is
    ''' flushed by the screen reader, so "Connection failed" — the one sentence
    ''' that distinguishes a dead connect from a slow one — could be issued,
    ''' traced, and never heard. Drained in openTheRadio.
    ''' </summary>
    Friend PendingConnectVerdict As String = Nothing
    Friend ReadOnly Property BootTraceFileName As String
        Get
            Dim rv As String = BaseConfigDir & "\" & InternalName
            If ProgramInstance > 1 Then
                rv &= ProgramInstance.ToString
            End If
            Return rv & "Trace.txt"
        End Get
    End Property
    Friend ReadOnly Property OldTraceFileName As String
        Get
            Dim rv As String = BaseConfigDir & "\" & InternalName
            If ProgramInstance > 1 Then
                rv &= ProgramInstance.ToString
            End If
            Return rv & "TraceOld.txt"
        End Get
    End Property
    Friend ReadOnly Property TraceArchiveDir As String
        Get
            Return BaseConfigDir & "\Traces"
        End Get
    End Property
    Friend ReadOnly Property DailyTraceFilePrefix As String
        Get
            Return InternalName & "Trace"
        End Get
    End Property

    ''' <summary>
    ''' Stem shared by this instance's live trace and every part file it rotates
    ''' out — "JJFlexRadioTrace" for instance 1, "JJFlexRadio2Trace" for the
    ''' second instance. Part files are "&lt;stem&gt;-&lt;stamp&gt;-part-NNN.txt".
    ''' </summary>
    Private ReadOnly Property LiveTraceStem As String
        Get
            Return Path.GetFileNameWithoutExtension(BootTraceFileName)
        End Get
    End Property

    Private Sub RotateBootTraceIfNeeded()
        Dim tracePath As String = BootTraceFileName
        If Not File.Exists(tracePath) Then
            ' No live leftover, but a previous run may still have left part
            ' files whose background compression never finished.
            ArchiveLeftoverTraceChains(Nothing)
            Return
        End If

        ' A leftover boot trace at this point means the previous app run did
        ' NOT clean-exit — clean exit calls ArchiveCurrentTraceSession which
        ' archives + deletes the source file. So the file's existence is
        ' evidence of a killed session. Archive it as outcome=killed BEFORE
        ' the legacy rotate-to-old logic runs, so stuck-session forensics
        ' (the original motivating scenario for trace persistence per
        ' memory/project_trace_persistence_design.md) survives next boot.
        Try
            Dim leftoverInfo As New FileInfo(tracePath)
            ' File creation time approximates when the prior app booted —
            ' good enough for the manifest's boot_time so duration_ms
            ' reflects roughly how long the prior app ran before being
            ' killed. Failing back to UtcNow would make every killed
            ' session look like duration_ms ≈ 0.
            ' Sweep any leftover part files first. If the killed run had rotated,
            ' its chain is adopted here and the live leftover becomes that
            ' chain's final part — so a killed marathon session reads as one
            ' sequence in the archive instead of a pile of unrelated files.
            '
            ' JOINED BY THE FILE'S OWN HEADER, not by the newest timestamp
            ' (Sprint 45 Track H7). A rotated or checkpointed live file begins
            ' "--- trace continues from part NNN (<part file>) ---", and that
            ' name carries the chain's stamp; that is the only evidence that
            ' this file and those parts are one session. When the file says so,
            ' the leftover live file IS evidence the run was killed — an archived
            ' session never leaves one — so the joined chain is marked killed;
            ' its identity is still an inventory id and stays marked orphaned.
            Dim adopted As LeftoverChainAdoption = ArchiveLeftoverTraceChains(tracePath)
            If adopted IsNot Nothing Then
                Dim finalPart As Integer = adopted.HighestPart + 1
                Dim partPath As String = RenameTraceToStampedPart(tracePath, adopted.Session.BootTimeUtc, finalPart)
                If Not String.IsNullOrEmpty(partPath) Then
                    adopted.Session.MarkOutcome(TraceSessionOutcome.Killed,
                        "Inferred from the leftover live trace at next launch, which names these parts as its own (no clean exit observed)")
                    SessionArchive.ArchiveSession(TraceArchiveDir, partPath, adopted.Session,
                        deleteSourceAfter:=False, partNumber:=finalPart, isFinalPart:=True)
                    Return
                End If
            End If

            Dim killedSession As New TraceSession(leftoverInfo.CreationTimeUtc.ToUniversalTime())
            killedSession.MarkOutcome(TraceSessionOutcome.Killed,
                "Inferred from leftover boot trace at next launch (no clean exit observed)")
            Dim relName As String = SessionArchive.ArchiveSession(
                TraceArchiveDir, tracePath, killedSession, deleteSourceAfter:=False)
            If Not String.IsNullOrEmpty(relName) Then
                ' Archive succeeded. Rename source to a stamp-named .txt so the
                ' next session opens a fresh JJFlexRadioTrace.txt, but the
                ' killed session's plain text is still readable in Notepad /
                ' screen reader for the plain-text retention window
                ' (PrunePlainTextTracesOlderThan, default 1 day). The LZMA
                ' .zip stays for the full 30-day archive retention regardless.
                RenameTraceToStamped(tracePath, killedSession.BootTimeUtc)
                Return
            End If
            ' If archive returned null, fall through to legacy rotate so we
            ' don't drop the trace entirely.
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            ' Fall through to legacy rotate — better to keep the trace as
            ' OldTraceFileName than lose it because of an archive bug.
        End Try

        Try
            If File.Exists(OldTraceFileName) Then
                File.Delete(OldTraceFileName)
            End If
            File.Move(tracePath, OldTraceFileName)
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    Private Sub ArchiveTraceFile(tracePath As String, traceDate As Date)
        Try
            Dim yearDir As String = Path.Combine(TraceArchiveDir, traceDate.ToString("yyyy"))
            Dim monthDir As String = Path.Combine(yearDir, traceDate.ToString("MM"))
            Directory.CreateDirectory(monthDir)
            Dim zipName As String = Path.Combine(monthDir, $"trace{traceDate:MMddyyyy}.zip")
            If File.Exists(zipName) Then
                File.Delete(zipName)
            End If
            Using archive As ZipArchive = ZipFile.Open(zipName, ZipArchiveMode.Create)
                ZipUtils.AddFileToArchive(archive, tracePath, "")
            End Using
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' SUNSET SWEEP — remove after the release that follows 4.1.17.
    '''
    ''' The daily-trace feature is retired (see the removal of
    ''' StartDailyTraceIfEnabled and the design's answered question 4). Nothing
    ''' writes date-stamped daily files any more, but a machine that ran an
    ''' older build may still have some sitting at the root of the settings
    ''' folder. This sweep archives and removes them once, so they age out
    ''' instead of living forever, and then it has no work left to do.
    '''
    ''' The gate on CurrentOp.KeepDailyTraceLogs is deliberately GONE: that
    ''' field is no longer read anywhere, and leaving the gate would have meant
    ''' the cleanup never ran on the machines that need it.
    '''
    ''' Pattern safety, since the glob looks alarming: it matches
    ''' "JJFlexRadioTrace*.txt", which also catches the live log and the
    ''' stamp-named plain-text files. Both fail the exact yyyyMMddHHmmss parse
    ''' below and are skipped. Only a true daily file gets touched.
    ''' </summary>
    Private Sub ArchiveOldDailyTraces()
        Try
            If Not Directory.Exists(BaseConfigDir) Then Return
            Dim today As Date = Date.Now.Date
            For Each tracePath As String In Directory.GetFiles(BaseConfigDir, DailyTraceFilePrefix & "*.txt")
                If tracePath.IndexOf("BootTrace", StringComparison.OrdinalIgnoreCase) >= 0 Then Continue For
                Dim name As String = Path.GetFileNameWithoutExtension(tracePath)
                Dim stampPart As String = name.Substring(DailyTraceFilePrefix.Length)
                Dim stamp As DateTime
                If Not DateTime.TryParseExact(stampPart, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, stamp) Then
                    Continue For
                End If
                If stamp.Date < today Then
                    ArchiveTraceFile(tracePath, stamp.Date)
                    Try
                        File.Delete(tracePath)
                    Catch ex As Exception
                        Tracing.ErrTraceOnly(ex)
                    End Try
                End If
            Next
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' The diagnostic log's persisted settings, loaded once at GetConfigInfo
    ''' before the log opens. App-level, not per-operator — the log has to be
    ''' running long before anyone picks an operator.
    '''
    ''' Never Nothing after GetConfigInfo; defaults to "on at normal detail",
    ''' which is exactly what this app did before the setting existed.
    ''' </summary>
    Friend DiagnosticsSettings As Radios.DiagnosticsConfig = New Radios.DiagnosticsConfig()

    ''' <summary>
    ''' True while a detailed capture is running. A capture is NOT a second
    ''' trace — there is exactly one trace stream — it is a temporary elevation
    ''' of the standing log to maximum detail, marked off as its own session.
    ''' </summary>
    Friend ReadOnly Property DetailedCaptureRunning As Boolean
        Get
            Return TraceCoordinator.CaptureRunning
        End Get
    End Property

    ''' <summary>
    ''' When the running capture began, or Nothing.
    '''
    ''' <para><b>The coordinator owns this now.</b> It was a module field that
    ''' Start set, Stop cleared and the drop archive cleared again — three writers,
    ''' none of them in the same transition as the archive that made the clearing
    ''' true. A capture "running" against a session that has already been archived
    ''' is #612 wearing different clothes, so the capture's identity and start
    ''' time change under the same gate as the session and the file.</para>
    ''' </summary>
    Private ReadOnly Property _captureStartedLocal As Date?
        Get
            Return TraceCoordinator.CaptureStartedLocal
        End Get
    End Property

    ''' <summary>
    ''' Where the capture that just STOPPED was archived to, so the surface can
    ''' offer "Export this capture..." without walking the archive. Cleared when
    ''' the next capture starts.
    '''
    ''' <para><b>A read of the coordinator's completed-capture slot, not a field
    ''' of its own.</b> The slot and its path used to be two module fields: a
    ''' completion checked the slot and then wrote the path in a second
    ''' statement, while a new capture reset both — so an old completion could
    ''' write its path into the new capture's slot (Sol's review of H3,
    ''' finding 3). They are one value under one lock now, claimed inside the
    ''' transition that starts a capture.</para>
    ''' </summary>
    Friend ReadOnly Property LastCaptureArchivePath As String
        Get
            Return TraceCoordinator.CompletedCaptureArchivePath
        End Get
    End Property

    ''' <summary>
    ''' Tell every diagnostics surface that the log's state changed — on, off,
    ''' detail level, capture started or stopped. The status line subscribes so
    ''' it re-reads reality rather than caching a copy of it. That caching is
    ''' exactly how the retired trace dialog (deleted in Sprint 31) ended up
    ''' announcing "Start tracing" for a trace that was already running.
    ''' </summary>
    Friend Sub RaiseDiagnosticLogStateChanged()
        Try
            JJFlexWpf.DiagnosticsBridge.NotifyStateChanged()
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Hand the WPF diagnostics surface its delegates. Called once at startup,
    ''' right after the config directory is known. JJFlexWpf cannot call into
    ''' this project by name — it is referenced BY it — so this is the seam, and
    ''' having exactly one seam is what stops the surface re-implementing the
    ''' plumbing the way the retired trace dialog did.
    ''' </summary>
    Friend Sub WireDiagnosticsBridge()
        Try
            JJFlexWpf.DiagnosticsBridge.DescribeState = Function() DescribeDiagnosticLogState()
            JJFlexWpf.DiagnosticsBridge.IsCapturing = Function() DetailedCaptureRunning
            JJFlexWpf.DiagnosticsBridge.KeepLog = Function() DiagnosticsSettings.KeepDiagnosticLog
            JJFlexWpf.DiagnosticsBridge.DetailLevel = Function() CInt(DiagnosticsSettings.DetailLevel)
            JJFlexWpf.DiagnosticsBridge.StartCapture = Sub(reason) StartDetailedCapture(reason)
            JJFlexWpf.DiagnosticsBridge.StopCapture = Sub() StopDetailedCapture()
            JJFlexWpf.DiagnosticsBridge.ApplySettings =
                Sub(keep, detail) ApplyDiagnosticLogSettings(keep, CType(detail, Radios.DiagnosticDetail))
            JJFlexWpf.DiagnosticsBridge.MeterStream = Function() DiagnosticsSettings.RecordMeterStream
            JJFlexWpf.DiagnosticsBridge.ApplyMeterStream = Sub(record) ApplyMeterStreamSetting(record)
            JJFlexWpf.DiagnosticsBridge.SpokenTranscript = Function() Radios.OutputChannelRecorder.RecordEnabled
            JJFlexWpf.DiagnosticsBridge.ApplySpokenTranscript = Sub(record) ApplySpokenTranscriptSetting(record)
            JJFlexWpf.DiagnosticsBridge.LiveLogPath =
                Function() If(Tracing.TraceFile, If(BootTrace, BootTraceFileName, String.Empty))
            JJFlexWpf.DiagnosticsBridge.LogFolder = Function() BaseConfigDir
            JJFlexWpf.DiagnosticsBridge.LastCaptureArchivePath =
                Function() If(LastCaptureArchivePath, String.Empty)
            JJFlexWpf.DiagnosticsBridge.DescribeStorage = Function() DescribeDiagnosticStorage()
            JJFlexWpf.DiagnosticsBridge.DescribeCrashReports = Function() CrashReporter.DescribeCrashReports()
            ' #181: the list of reports waiting for an answer reads the folder
            ' itself (Radios.CrashReportStore); only sending needs the crash
            ' reporter, behind the same question the crash asks.
            JJFlexWpf.DiagnosticsBridge.CrashReportFolder = Function() CrashReporter.CrashReportDir
            JJFlexWpf.DiagnosticsBridge.OfferToSendCrashReport = Sub(path) CrashReporter.OfferToSendCrashReport(path)
            JJFlexWpf.DiagnosticsBridge.CrashRetention = Function() DiagnosticsSettings.UnresolvedCrashRetention
            JJFlexWpf.DiagnosticsBridge.ApplyCrashRetention = Sub(value) ApplyCrashRetentionSetting(value)
            JJFlexWpf.DiagnosticsBridge.DeleteLooseLogs = Function() DeleteLoosePlainTextTraces()
            JJFlexWpf.DiagnosticsBridge.DeleteResolvedCrashReports =
                Function() CrashReporter.DeleteResolvedCrashReports()
            JJFlexWpf.DiagnosticsBridge.DescribeBytes = Function(b) DescribeBytes(b)
            JJFlexWpf.DiagnosticsBridge.OpenSavedLogs = Sub() ShowSavedDiagnosticLogs()
            JJFlexWpf.DiagnosticsBridge.SaveProblemReport = Sub() DebugInfo.GetDebugInfo()
            JJFlexWpf.DiagnosticsBridge.Speak = Sub(msg) SpeakDiagnostics(msg)

            ' The failure-moment offer. Installed here because this runs on the
            ' UI thread at startup, and the dispatcher it captures is the one
            ' that can actually show a window later, from whatever thread the
            ' failure happened on.
            JJFlexWpf.DiagnosticOffer.IsTransmitting =
                Function() RigControl IsNot Nothing AndAlso RigControl.Transmit
            JJFlexWpf.DiagnosticOffer.Install()

            ' The radio-side drop archive (#566's bridge). Two halves, both wired
            ' here because both need this project: the hook that does the
            ' archiving lives in this file, and the window that shows the path
            ' needs the UI thread's dispatcher, which is the thread this runs
            ' on. Radios.dll cannot call either by name — it is referenced BY
            ' this project — so this is the seam, exactly as above.
            Radios.CaptureArchive.ArchiveHook =
                Function(request As Radios.CaptureArchiveRequest) ArchiveCaptureForConnectionDrop(request)
            JJFlexWpf.CaptureArchiveWatch.Install()

            ' Recording health (Sprint 45 Track H7, Astra's ruling): a failed
            ' recovery record, a failed archive or a sink that stopped writing
            ' reaches the operator through the SAME route as every other
            ' failure — the Problems list and its one queued announcement —
            ' rather than only through a trace that may be the file that
            ' failed. Installed after the offer so the first report has
            ' somewhere to land.
            Radios.RecordingHealthWatch.Install()
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

#Region "The running-cost register (#253)"

    ''' <summary>
    ''' The sampler behind the threshold read. Thirty seconds, and it does
    ''' nothing but LOOK — see WireRunningCostRegister for why that is not the
    ''' timer Noel ruled out.
    ''' </summary>
    Private _runningCostSampler As System.Threading.Timer

    ''' <summary>
    ''' Declare everything expensive to <see cref="Radios.RunningCostRegister"/>
    ''' — task #253, "one register, not scattered per-feature reminders".
    ''' </summary>
    ''' <remarks>
    ''' <para><b>Why the standing registrations live here rather than inside
    ''' each feature.</b> Every one of them is a PREDICATE over state that
    ''' already exists — DetailedCaptureRunning, MeterTraceStream.Enabled,
    ''' OutputChannelRecorder.RecordEnabled, MeterToneEngine.Enabled. Nothing
    ''' has to be told when they start or stop, so nothing can forget to tell
    ''' it, and the whole inventory of what this application does that costs
    ''' something is one readable table instead of five call sites nobody can
    ''' find. Transient things — the meter test tone — still register
    ''' themselves at the point they start, because a two-second tone has no
    ''' state anywhere to ask about.</para>
    '''
    ''' <para><b>Why the always-on log and the meter tones are Routine.</b> The
    ''' register exists for things a reasonable operator could be UNAWARE of.
    ''' The diagnostic log is on for everybody by default and the meter tones
    ''' are audible by definition, so neither raises the exit prompt — but both
    ''' answer the on-demand read, because "what is running" that leaves out
    ''' things that are running is not an answer. Routine is a statement about
    ''' noticeability, not about size.</para>
    '''
    ''' <para><b>Why the sampler is not the timer Noel ruled out.</b> The ruling
    ''' was "on a threshold, never on a timer", and it is about ANNOUNCING:
    ''' periodic nagging trains the operator to ignore the channel, which costs
    ''' more than it saves. Poll only measures. A poll that finds nothing
    ''' crossed says nothing, however often it runs, and each bound speaks at
    ''' most once per run. Something has to sample a growing file for a bound to
    ''' be noticed at all.</para>
    ''' </remarks>
    Friend Sub WireRunningCostRegister()
        Try
            ' ── The always-on diagnostic log ──────────────────────────────
            ' Routine: on for every operator since install. #194's closing
            ' point is that none of them were ever told, and this read is where
            ' they can now find out.
            Dim standingLog As New Radios.RunningCost("diagnostic-log", "The diagnostic log")
            ' TraceCoordinator.Recording, not Tracing.On. The latter is now the
            ' EMISSION gate and stays raised for the life of the process once
            ' anything has opened a sink; the question here is whether a log is
            ' actually being written, which only the boundary knows.
            standingLog.IsRunning = Function() DiagnosticsSettings.KeepDiagnosticLog _
                                                AndAlso TraceCoordinator.Recording _
                                                AndAlso Not DetailedCaptureRunning
            standingLog.DescribeCost = Function() DescribeBytes(LiveLogBytes())
            standingLog.StopHow = "go to Settings, then Diagnostics"
            standingLog.SurvivesRestart = True
            standingLog.Weight = Radios.RunningCostWeight.Routine
            Radios.RunningCostRegister.Register(standingLog)

            ' ── A detailed capture ────────────────────────────────────────
            ' Notable, and the one registrant that already had a stop the
            ' operator can reach from anywhere.
            Dim capture As New Radios.RunningCost("detailed-capture", "Detailed diagnostic capture")
            capture.IsRunning = Function() DetailedCaptureRunning
            capture.DescribeCost = Function() DescribeCaptureCost()
            capture.Measure = Function() LiveLogBytes()
            ' 10 MB is already larger than any session ever measured: the
            ' biggest on record ran 08:41 to 09:56 and came to 3.65 MB, and the
            ' 2026-08-25 capture that started all this was 4.7 MB. So the first
            ' bound means "this is bigger than a normal day", not "this is big".
            capture.Thresholds = New Long() {10L * 1024L * 1024L, 50L * 1024L * 1024L, 200L * 1024L * 1024L}
            capture.DescribeThreshold = Function(b) DescribeBytes(b)
            capture.Stop = Sub() StopDetailedCapture()
            capture.StopHow = "press Control J, then Control D"
            capture.Weight = Radios.RunningCostWeight.Notable
            Radios.RunningCostRegister.Register(capture)

            ' ── Meter stream recording ────────────────────────────────────
            ' The registrant this whole feature was built for. Persisted, silent,
            ' and the measured firehose: 418,004 lines in one 50-minute capture
            ' on 2026-08-21, 25.7 MB of its 52.4 MB.
            Dim meterStream As New Radios.RunningCost("meter-stream", "Meter stream recording")
            meterStream.IsRunning = Function() Radios.MeterTraceStream.Enabled
            meterStream.DescribeCost = Function() DescribeMeterLines(Radios.MeterTraceStream.LinesWritten)
            meterStream.Measure = Function() Radios.MeterTraceStream.LinesWritten
            meterStream.Thresholds = New Long() {100000L, 500000L, 2000000L}
            meterStream.DescribeThreshold = Function(n) DescribeMeterLines(n)
            meterStream.Stop = Sub() ApplyMeterStreamSetting(False)
            meterStream.StopHow = "go to Settings, then Diagnostics"
            meterStream.SurvivesRestart = True
            meterStream.Weight = Radios.RunningCostWeight.Notable
            Radios.RunningCostRegister.Register(meterStream)

            ' ── The spoken transcript ─────────────────────────────────────
            ' Cheap on disk and still Notable: it persists, it records
            ' everything the operator heard, and nothing else in the app says
            ' it is on.
            Dim transcript As New Radios.RunningCost("spoken-transcript", "Spoken transcript")
            transcript.IsRunning = Function() Radios.OutputChannelRecorder.RecordEnabled
            transcript.DescribeCost = Function() DescribeFileBytes(Radios.OutputChannelRecorder.TranscriptPath)
            transcript.Stop = Sub() ApplySpokenTranscriptSetting(False)
            transcript.StopHow = "go to Settings, then Diagnostics"
            transcript.SurvivesRestart = True
            transcript.Weight = Radios.RunningCostWeight.Notable
            Radios.RunningCostRegister.Register(transcript)

            ' ── Meter tones ───────────────────────────────────────────────
            ' Routine because it is audible. It is here so the on-demand read
            ' is complete, and because the switch persists — which is worth
            ' hearing when the radio is disconnected and the tones are
            ' therefore silent while still switched on.
            Dim meterTones As New Radios.RunningCost("meter-tones", "Meter tones")
            meterTones.IsRunning = Function() JJFlexWpf.MeterToneEngine.Enabled
            meterTones.DescribeCost = Function() DescribeSoundingMeters()
            meterTones.Stop = Sub()
                                  JJFlexWpf.MeterToneEngine.Enabled = False
                                  JJFlexWpf.AudioOutputConfig.KeepChoiceBeforeLoad(Sub(c) c.MeterTonesEnabled = False)
                              End Sub
            meterTones.StopHow = "press Control J, then Control T"
            meterTones.SurvivesRestart = True
            meterTones.Weight = Radios.RunningCostWeight.Routine
            Radios.RunningCostRegister.Register(meterTones)

            AddHandler Radios.RunningCostRegister.ThresholdCrossed, AddressOf OnRunningCostThreshold

            _runningCostSampler = New System.Threading.Timer(
                Sub(state) SampleRunningCosts(),
                Nothing,
                TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(30))
        Catch ex As Exception
            ' A register that cannot be wired must not stop the app booting. The
            ' cost of losing it is that nothing announces instrumentation, which
            ' is exactly where we were before it existed.
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>Stop sampling. Called on the way out so a tick cannot land mid-teardown.</summary>
    Friend Sub StopRunningCostSampler()
        Try
            _runningCostSampler?.Dispose()
            _runningCostSampler = Nothing
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    Private Sub SampleRunningCosts()
        If Ending Then Return
        Try
            ' Not mid-over. The bound is not going anywhere, and a spoken
            ' warning while the operator is transmitting is one their own
            ' microphone may well pick up. SKIPPING the poll rather than
            ' swallowing its result is the load-bearing half: nothing gets
            ' marked as announced, so the warning arrives on the first poll
            ' after unkeying instead of being lost.
            If RigControl IsNot Nothing AndAlso RigControl.Transmit Then Return
            Radios.RunningCostRegister.Poll()
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Say that something crossed a bound. Critical, because the operator
    ''' cannot see it and by definition did not ask; NOT interrupting, because
    ''' a size warning is never more urgent than the sentence already in
    ''' flight.
    ''' </summary>
    Private Sub OnRunningCostThreshold(sender As Object, e As Radios.RunningCostThresholdEventArgs)
        Try
            Tracing.TraceLine("RunningCost: " & e.Reading.Id & " crossed " &
                              e.Threshold.ToString(CultureInfo.InvariantCulture))
            Radios.ScreenReaderOutput.Speak(e.Sentence, VerbosityLevel.Critical)
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' The exit read of the register — Noel's ruled priority boundary. Returns
    ''' False to cancel the exit.
    ''' </summary>
    ''' <remarks>
    ''' Only Notable registrations reach the prompt, so an ordinary exit is
    ''' still a silent exit. Any failure here returns True: a prompt that breaks
    ''' must never trap the operator inside the application.
    '''
    ''' <para>An operator who ticked "Don't ask me this again" and chose Close
    ''' anyway gets exactly that: a silent close with the instrumentation left
    ''' as it is. That is not a quiet loss of the report — Settings,
    ''' Notifications, Messages You Have Silenced lists this prompt by name and
    ''' puts it back (#267). The checkbox was added only once that list
    ''' existed.</para>
    ''' </remarks>
    Friend Function ConfirmStillRunningAtExit() As Boolean
        Try
            Dim notable = Radios.RunningCostRegister.Snapshot().
                Where(Function(r) r.Weight = Radios.RunningCostWeight.Notable).ToList()
            If notable.Count = 0 Then Return True

            If Radios.AdvisorySuppression.IsSuppressed(Radios.AdvisoryKeys.StillRunningAtExit) Then
                Tracing.TraceLine("ExitApplication: still-running prompt is silenced; closing with instrumentation left on")
                Return True
            End If

            Dim dlg As New JJFlexWpf.Dialogs.StillRunningDialog(notable)
            dlg.ShowDialog()

            Select Case dlg.Choice
                Case JJFlexWpf.Dialogs.StillRunningChoice.StayOpen
                    Tracing.TraceLine("ExitApplication: cancelled at the still-running prompt")
                    Return False

                Case JJFlexWpf.Dialogs.StillRunningChoice.StopThenClose
                    Dim stopped = Radios.RunningCostRegister.StopAll(True)
                    ' SpeakAndWait, not Speak: this is the app changing the
                    ' operator's persisted settings on their behalf, and a
                    ' queued utterance does not survive process exit. If it is
                    ' worth doing it is worth being heard.
                    Dim msg As String = If(stopped.Count > 0,
                        Radios.Lexicon.Get("logging.running.stopped",
                                           ("names", String.Join(", ", stopped))),
                        Radios.Lexicon.Get("logging.running.stopped_none"))
                    Radios.ScreenReaderOutput.SpeakAndWait(msg)
                    Return True

                Case Else
                    Tracing.TraceLine("ExitApplication: closing with instrumentation left on")
                    Return True
            End Select
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            Return True
        End Try
    End Function

    ''' <summary>Size of the log file currently being written, or zero.</summary>
    Private Function LiveLogBytes() As Long
        Try
            Dim path As String = If(Tracing.TraceFile, If(BootTrace, BootTraceFileName, String.Empty))
            If String.IsNullOrEmpty(path) Then Return 0
            Dim fi As New FileInfo(path)
            Return If(fi.Exists, fi.Length, 0L)
        Catch
            Return 0
        End Try
    End Function

    Private Function DescribeCaptureCost() As String
        Dim size As String = DescribeBytes(LiveLogBytes())
        If _captureStartedLocal.HasValue Then
            Return size & ", " & Radios.Lexicon.Get("logging.running.since",
                                                    ("clock", FormatClock(_captureStartedLocal.Value)))
        End If
        Return size
    End Function

    ''' <summary>
    ''' The meter stream's cost, or Nothing before it has written anything.
    ''' </summary>
    ''' <remarks>
    ''' Nothing rather than "0 meter lines into the log", which is what an
    ''' operator hears when meter recording is left on and no radio ever
    ''' connected — a number that adds nothing to the sentence it lengthens.
    ''' The switch being on is the fact worth speaking; the count is only worth
    ''' speaking once there is one.
    ''' </remarks>
    Private Function DescribeMeterLines(count As Long) As String
        If count <= 0 Then Return Nothing
        Return Radios.Lexicon.Get("logging.running.meter_lines",
                                  ("count", count.ToString("N0", CultureInfo.CurrentCulture)))
    End Function

    Private Function DescribeSoundingMeters() As String
        Try
            ' Enumerable.Count explicitly: VB binds a bare .Count on List(Of T)
            ' to the PROPERTY and then reports the lambda as an index, which is
            ' a confusing error for a line that reads perfectly in C#.
            Dim n As Integer = Enumerable.Count(JJFlexWpf.MeterToneEngine.Slots, Function(s) s.Enabled)
            Return Radios.Lexicon.Get("logging.running.tone_slots",
                                      ("count", n.ToString(CultureInfo.CurrentCulture)))
        Catch
            Return Nothing
        End Try
    End Function

    Private Function DescribeFileBytes(path As String) As String
        Try
            If String.IsNullOrEmpty(path) Then Return Nothing
            Dim fi As New FileInfo(path)
            If Not fi.Exists Then Return Nothing
            Return DescribeBytes(fi.Length)
        Catch
            Return Nothing
        End Try
    End Function

#End Region

    ' StartLogAtPath / StopLogSessionAware removed Sprint 31 (#103) along with
    ' the retired trace dialog they served. Nothing else called either one:
    ' redirecting the log to a file of the operator's choosing was that
    ' dialog's whole idea, and it is the idea the diagnostic-log surface
    ' replaced. The log now lives in one place, rotates there, archives there,
    ' and is exported by copying — not by being pointed somewhere else while it
    ' runs. The rule those two existed to protect still holds and is now
    ' enforced by there being no way to break it: opening and closing a trace
    ' file is TraceCoordinator's alone, and it settles the session in the same
    ' transition.

    ''' <summary>
    ''' Open the Saved Diagnostic Logs window — the repurposed TraceAdmin form,
    ''' which held a working archive browser that nothing in the app had
    ''' instantiated since it was built. This is the entrance that makes it
    ''' reachable again.
    ''' </summary>
    Friend Sub ShowSavedDiagnosticLogs()
        Try
            Using dlg As New TraceAdmin()
                dlg.ShowDialog(AppShellForm)
            End Using
        Catch ex As Exception
            Tracing.ErrMessageTrace(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Outcome detail prefix stamped on a capture's manifest entry so the
    ''' browser and any future bundle picker can label it as a capture rather
    ''' than as an ordinary session.
    ''' </summary>
    Friend Const CaptureOutcomeDetailPrefix As String = "Detailed capture: "

    ''' <summary>
    ''' CaptureState — the one line an outside reader can trust about this log.
    '''
    ''' Written at every transition: boot, capture start, capture stop, standing
    ''' log resume, detail-level change, and (with level=Off) as the last line
    ''' of any session being archived. The LAST CaptureState line in a
    ''' file is therefore the truth about that file: capture=on means a detailed
    ''' capture is writing it right now, level names the trace detail, and a
    ''' archived file always ends saying capture=off level=Off.
    '''
    ''' This exists because inferring the state from outside was proven wrong on
    ''' 2026-08-21: jjprobe judged "is a capture running" by sniffing the last
    ''' 64 KB of the log for Verbose utterances — which the meter firehose had
    ''' long since pushed out of any 64 KB window — pressed Ctrl+J, Ctrl+D to
    ''' "start" a capture, toggled the one already running, then read old
    ''' Verbose lines out of the archived file and reported the speech channel
    ''' healthy. The app knows its own state; from now on it says so where any
    ''' reader of the file can find it.
    '''
    ''' The wording is a CONTRACT with tools/uia-probe (TraceLog.ParseStateMarker
    ''' in Observe.cs): one line, key=value, scalar fields first and the two
    ''' paths last because paths contain spaces —
    ''' CaptureState: capture=on|off level=[TraceLevel] instance=[N]
    ''' started=[session start, ISO 8601 UTC] version=[app version]
    ''' app=[full path of the app assembly] file=[full path being written]
    ''' Change either side only in step with the other.
    ''' </summary>
    ''' <param name="captureOn">Explicit state, for the moments when
    ''' DetailedCaptureRunning has not caught up with the transition being
    ''' recorded (archiving a capture that is still nominally running).</param>
    ''' <param name="levelOverride">Explicit level, for the archive marker —
    ''' TraceLevel.Off means "this file is finished, nobody is writing it".</param>
    ''' <remarks>
    ''' <para><b>The archive marker is not written here any more.</b> The last
    ''' CaptureState line of an archived file is written by
    ''' <c>TraceCoordinator</c>, straight into that session's own sink while it
    ''' holds the boundary — because writing it through <c>Tracing.TraceLine</c>
    ''' means writing it to whatever sink is CURRENT, which during a race is
    ''' exactly the wrong file. Both writers render it through
    ''' <c>JJTrace.TraceStateMarker</c>, so the contract with uia-probe has one
    ''' implementation.</para>
    ''' </remarks>
    Friend Sub TraceCaptureStateMarker(Optional captureOn As Boolean? = Nothing,
                                       Optional levelOverride As TraceLevel? = Nothing)
        Try
            If Not TraceCoordinator.Recording Then Return
            Dim isOn As Boolean = If(captureOn, DetailedCaptureRunning)
            Dim lvl As TraceLevel = If(levelOverride, Tracing.TheSwitch.Level)
            Dim asmPath As String = If(myAssembly IsNot Nothing,
                                       myAssembly.Location,
                                       Assembly.GetEntryAssembly()?.Location)
            Dim sess As TraceSession = TraceSessionContext.Current
            Dim startedUtc As Date = If(sess IsNot Nothing, sess.BootTimeUtc, Date.UtcNow)
            ' The no-level overload on purpose: a state line that only appears
            ' at some detail levels is a state line a reader cannot rely on
            ' finding. And as a RECORD with TraceStateMarker's own kind (#625),
            ' so the file introduces the line where it first appears in each
            ' part, in the renderer's words.
            Tracing.TraceRecord(TraceStateMarker.Record, TraceStateMarker.Render(
                isOn, lvl, ProgramInstance, startedUtc,
                If(myVersion IsNot Nothing, myVersion.ToString(), "unknown"),
                If(asmPath, String.Empty),
                If(Tracing.TraceFile, String.Empty)))
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Say out loud what a boundary transition did, once the gate is released.
    '''
    ''' <para>Nothing inside the boundary may log through <c>Tracing</c> — that
    ''' would take the framework's trace lock in the opposite order from every
    ''' ordinary write, which is the inversion the whole lock discipline exists
    ''' to avoid. So faults are collected under the gate and published here.</para>
    ''' </summary>
    Friend Sub ReportTraceTransition(result As TraceTransitionResult,
                                     Optional level As TraceLevel = TraceLevel.Info)
        If result Is Nothing Then Return
        Try
            If result.DeferredFaults IsNot Nothing Then
                For Each fault As String In result.DeferredFaults
                    Tracing.TraceLine(fault, TraceLevel.Warning)
                Next
            End If
            If Not String.IsNullOrEmpty(result.Explanation) Then
                Dim lvl As TraceLevel = level
                If result.Status = TraceTransition.NotCurrent _
                   OrElse result.Status = TraceTransition.Failed _
                   OrElse result.RestartFailed Then
                    lvl = TraceLevel.Warning
                End If
                Tracing.TraceLine(result.Explanation, lvl)
            End If
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Where this run's settings actually came from. Decided before tracing
    ''' existed, so it is reported once tracing is on or not at all, and a run
    ''' using settings that are not the operator's must never be silent about
    ''' it, in either direction. Written at boot when the standing log is on,
    ''' and at the head of every detailed capture (#1057), so a capture made
    ''' with the standing log off still says which tree it used. A run on the
    ''' operator's own settings writes nothing here, as before.
    ''' </summary>
    Private Sub TraceConfigLocation()
        If UsingTemporaryConfigDir Then
            Tracing.TraceLine(
                "ConfigLocation: TEMPORARY settings tree in use at " & BaseConfigDir &
                " (" & Radios.RadioConfig.ConfigDirOverrideVariable & " is set). " &
                "The operator's normal settings are NOT being read or written by this run.",
                TraceLevel.Warning)
        End If
        If ConfigDirRefusal IsNot Nothing Then
            Tracing.TraceLine("ConfigLocation: " & ConfigDirRefusal, TraceLevel.Warning)
        End If
    End Sub

    ''' <summary>
    ''' Start a detailed capture: archive whatever session is open, begin a
    ''' fresh one at maximum detail, and remember the standing level so Stop can
    ''' put it back.
    '''
    ''' There is no level choice here on purpose. A capture exists to hand the
    ''' developer maximum evidence; offering less is a trap dressed as a
    ''' courtesy. Four callers share this one implementation: the Diagnostics
    ''' tab, the Command Finder command, the Ctrl+J Ctrl+D chord, and — later —
    ''' the feedback dialog's "detailed trace" toggle.
    '''
    ''' Idempotent: starting a capture that is already running is a no-op that
    ''' still speaks, so the operator is never left guessing.
    ''' </summary>
    ''' <param name="reason">Short phrase recorded in the session manifest.</param>
    Friend Sub StartDetailedCapture(Optional reason As String = "user requested")
        If DetailedCaptureRunning Then
            SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.already_running",
                                                 ("started", FormatClock(_captureStartedLocal.Value))))
            Return
        End If

        If TraceCoordinator.ShuttingDown Then
            ' Exit is committed. A capture started now would open a file the
            ' teardown is about to abandon, and the next boot would read it as a
            ' killed session.
            Tracing.TraceLine("StartDetailedCapture: refused — exit is committed", TraceLevel.Warning)
            SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.start_failed"))
            Return
        End If

        Try
            ' One transition: settle whatever was open, and open the capture in
            ' its place. Nothing may ever flip the switch without settling first
            ' — that bypass is what made the old dialog's traces invisible to the
            ' browser and got the leftover file falsely tagged "killed" at the
            ' next boot — and doing it as two steps is what let a third caller
            ' arrive in between (#612).
            Tracing.TheSwitch.Level = TraceLevel.Verbose
            Dim opened As TraceTransitionResult = BeginCaptureSession(reason)
            ReportTraceTransition(opened)
            ' Ask whether THIS TRANSITION started a capture — a fact it reports —
            ' not whether tracing is on, and not whether a capture is running
            ' now. A refusal because something was already recording reports
            ' tracing on perfectly truthfully; and a capture that started and was
            ' then archived by a drop a moment later really did start, so re-reading
            ' "is one running?" would call a real start a failure.
            If opened.StartedCaptureId = Guid.Empty Then
                Throw New InvalidOperationException(
                    "the detailed capture's trace session did not open (" & opened.Status.ToString() & ")")
            End If

            ' The completed-capture slot was claimed INSIDE that transition, so a
            ' late completion belonging to the PREVIOUS capture cannot write its
            ' path over this one — there is no reset here to undo.
            LastUserTraceFile = Tracing.TraceFile
            Tracing.TraceLine(
                $"Detailed capture started {Date.Now:O} reason={reason} level={Tracing.TheSwitch.Level}")
            TraceCaptureStateMarker()
            ' Which settings tree this run uses, restated at the head of every
            ' capture (#1057): with the standing log off, the boot lines never
            ' reached any file, so a capture made under a throwaway tree could
            ' not say so.
            TraceConfigLocation()
            ' Which speech backend, which reader, which TIER — restated at the
            ' head of EVERY capture, not only at startup (#283). The startup
            ' line already said "reader=NVDA" on an evening spent under JAWS,
            ' and it appeared in no capture anybody was reading, so four traces
            ' were studied closely and none could say what the application was
            ' talking to. One line, filed where the reader is looking.
            Radios.ScreenReaderOutput.TraceBackend()
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.start_failed"))
            ' The reporting pipeline failing is the one case where the offer is
            ' also the fallback: if the capture will not start, the standing log
            ' is the only evidence there is going to be.
            Radios.OperationFailure.Report(Radios.FailureKind.ReportingFailed,
                Radios.Lexicon.Get("logging.capture.start_failed_what"),
                Radios.Lexicon.Get("logging.capture.start_failed_detail"))
            RaiseDiagnosticLogStateChanged()
            Return
        End Try

        ' The sentence names the way to stop that fits the door it came in by.
        ' "From this button" is true only on the Diagnostics tab; the chord
        ' works from anywhere, so it names itself; any other caller (a check
        ' run's own recording, which says how it ends) gets the plain line.
        Select Case reason
            Case JJFlexWpf.DiagnosticsBridge.DiagnosticsTabDoor
                SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.started"))
            Case JJFlexWpf.DiagnosticsBridge.ChordDoor
                SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.started_from_chord"))
            Case Else
                SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.started_plain"))
        End Select
        RaiseDiagnosticLogStateChanged()
    End Sub

    ''' <summary>
    ''' Stop a detailed capture: archive the capture as its own session, restore
    ''' the standing detail level, and keep the always-on log running.
    '''
    ''' That last clause is the repair. Stopping a manual trace used to turn
    ''' tracing off entirely, and the machine then flew unrecorded until the
    ''' next launch — so the one moment an operator had proved they were hunting
    ''' a problem was the moment the app stopped watching.
    ''' </summary>
    ''' <remarks>
    ''' <para><b>Identity and handle are read together</b>, from one immutable
    ''' observation, and both are verified inside the boundary. Reading "is a
    ''' capture running", then "which session", then archiving, was three reads
    ''' of a world that another thread can change between any two of them.</para>
    '''
    ''' <para><b>A second Stop gets the same ticket, not a second archive.</b>
    ''' The capture's identity is the operation id, so the boundary answers a
    ''' repeat with AlreadyClaimed — no extra restart, no second speech about a
    ''' capture that was already saved.</para>
    '''
    ''' <para><b>The saved path is written back only if it is still this
    ''' capture's slot.</b> Compression finishes later, and by then the operator
    ''' may have started another capture; an old completion overwriting
    ''' <see cref="LastCaptureArchivePath"/> would point the Export button at the
    ''' wrong evening. "Accepted" means the file was detached and queued — the
    ''' saved result is supported only by a committed archive.</para>
    ''' </remarks>
    Friend Sub StopDetailedCapture()
        Dim observed As TraceObservation = TraceCoordinator.Observe()
        If Not observed.CaptureRunning Then
            SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.not_running"))
            Return
        End If

        Dim started As Date = If(observed.CaptureStartedLocal.HasValue,
                                 observed.CaptureStartedLocal.Value, Date.Now)
        Dim spoken As String
        Try
            Dim minutes As Integer = CInt(Math.Max(0, Math.Round((Date.Now - started).TotalMinutes)))

            ' Archive under a capture-flavoured outcome detail so the browser
            ' can say "Detailed capture, tonight at 8:14 PM" instead of listing
            ' it as one more anonymous session. The "stopped" line goes in as a
            ' terminal record so it lands in THIS capture's file rather than in
            ' whatever session is current by the time it is written.
            Dim result As TraceTransitionResult = TraceCoordinator.TryArchive(
                New TraceArchiveRequest With {
                    .Expected = observed.Handle,
                    .ExpectedCaptureId = observed.CaptureId,
                    .RequireCaptureRunning = True,
                    .OperationId = observed.CaptureId,
                    .Outcome = TraceSessionOutcome.CleanExit,
                    .OutcomeDetail = CaptureOutcomeDetailPrefix &
                        $"{FormatClock(started)}, {DescribeMinutes(minutes)}",
                    .TerminalLines = New TraceRecord() {
                        $"Detailed capture stopped {Date.Now:O} after about {minutes} minute(s)"},
                    .Resume = TraceResumeIntent.Standing
                })

            If Not result.Owned Then
                ' Somebody else already ended this recording — a drop's archive, an
                ' exit. Refused as a refusal: nothing archived twice, nothing
                ' restarted twice.
                ReportTraceTransition(result, TraceLevel.Warning)
                SpeakDiagnostics(Radios.Lexicon.Get("logging.capture.save_problem"))
                RaiseDiagnosticLogStateChanged()
                Return
            End If

            ReportTraceTransition(result)
            RememberCaptureArchiveWhenCommitted(result, observed.CaptureId)

            If result.TracingOn Then
                Tracing.TheSwitch.Level = DiagnosticsSettings.TraceLevel
                Tracing.TraceLine(
                    $"Diagnostic log resumed at {Tracing.TheSwitch.Level} after a detailed capture")
                TraceCaptureStateMarker()
            End If

            spoken = Radios.Lexicon.Get("logging.capture.saved",
                                        ("started", FormatClock(started)), ("duration", DescribeMinutes(minutes)))
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            spoken = Radios.Lexicon.Get("logging.capture.save_problem")
        End Try

        SpeakDiagnostics(spoken)
        RaiseDiagnosticLogStateChanged()
    End Sub

    ''' <summary>
    ''' Write the archive path back when — and only when — the archive is
    ''' really committed AND the completed-capture slot still refers to this
    ''' capture. An old completion must not undo a newly started capture's
    ''' reset of the field.
    ''' </summary>
    Private Sub RememberCaptureArchiveWhenCommitted(result As TraceTransitionResult, captureId As Guid)
        If result?.Ticket Is Nothing Then Return
        Dim ticket = result.Ticket
        ticket.Completion?.ContinueWith(
            Sub(t)
                Try
                    Dim done As TraceArchiveCompletion = t.Result
                    If done Is Nothing OrElse Not done.ArchiveCommitted Then Return
                    ' Check and write are ONE step, inside the coordinator: the
                    ' slot either still belongs to this capture and takes the
                    ' path, or it has moved on and nothing is written.
                    If Not TraceCoordinator.RecordCaptureArchive(captureId, done.ArchiveFullPath) Then Return
                    RaiseDiagnosticLogStateChanged()
                Catch ex As Exception
                    Tracing.ErrTraceOnly(ex)
                End Try
            End Sub, TaskScheduler.Default)
    End Sub

    ''' <summary>
    ''' Open a fresh session at maximum detail and mark it as the operator's
    ''' detailed capture, settling whatever was open in the same transition.
    ''' </summary>
    Private Function BeginCaptureSession(reason As String) As TraceTransitionResult
        Dim observed As TraceObservation = TraceCoordinator.Observe()
        If observed.Handle IsNot Nothing Then
            Dim archived_ As TraceTransitionResult = TraceCoordinator.TryArchive(
                New TraceArchiveRequest With {
                    .Expected = observed.Handle,
                    .OperationId = Guid.NewGuid(),
                    .Outcome = TraceSessionOutcome.CleanExit,
                    .OutcomeDetail = "Standing diagnostic log closed to begin a detailed capture",
                    .Resume = TraceResumeIntent.Explicit,
                    .ResumeLevel = TraceLevel.Verbose,
                    .SuccessorIsCapture = True
                })
            ReportTraceTransition(archived_)
            ' The successor was made the capture INSIDE that transition — there
            ' is no second step for a drop or a Stop to land in front of.
            If archived_.Owned AndAlso archived_.SuccessorOpened Then Return archived_
        End If
        Return TraceCoordinator.Begin(BootTraceFileName, TraceLevel.Verbose, asDetailedCapture:=True)
    End Function

    ''' <summary>Toggle the detailed capture. The chord and the button share this.</summary>
    Friend Sub ToggleDetailedCapture(Optional reason As String = "user requested")
        If DetailedCaptureRunning Then StopDetailedCapture() Else StartDetailedCapture(reason)
    End Sub

    ''' <summary>
    ''' Apply a changed KeepDiagnosticLog / DetailLevel immediately and persist
    ''' it. Settings are intents: the operator's choice takes effect now AND
    ''' next launch, without an OK button in between.
    ''' </summary>
    Friend Sub ApplyDiagnosticLogSettings(keepLog As Boolean, detail As Radios.DiagnosticDetail)
        Dim wasOn As Boolean = DiagnosticsSettings.KeepDiagnosticLog
        DiagnosticsSettings.KeepDiagnosticLog = keepLog
        DiagnosticsSettings.DetailLevel = detail
        If Not DiagnosticsSettings.Save(BaseConfigDir) Then
            ' The choice is live for this session either way — refusing an intent
            ' because the disk was busy hands the disk's problem to the operator.
            ' But say plainly that it will not survive a restart, and offer the
            ' evidence, because otherwise they find out at the next launch when
            ' the setting is quietly back where it was.
            Radios.OperationFailure.Report(Radios.FailureKind.SettingNotSaved,
                "Your diagnostic settings could not be saved",
                "The change is in effect right now, but it will not be there the next time you start JJ Flexible Radio Access. " &
                "Something stopped the settings file from being written.")
        End If

        ' The operator's standing intent, told to the boundary rather than
        ' re-derived at every restart. A successor opens because they keep a
        ' standing log, not because a worker assumed one.
        TraceCoordinator.SetStandingIntent(keepLog, DiagnosticsSettings.TraceLevel)

        Try
            Dim observed As TraceObservation = TraceCoordinator.Observe()
            If observed.CaptureRunning Then
                ' A capture outranks the standing level while it runs; the new
                ' level lands when the capture stops. Say so rather than
                ' silently appearing to do nothing.
                Tracing.TraceLine(
                    $"Diagnostic settings changed during a capture: keepLog={keepLog} detail={detail}",
                    TraceLevel.Info)
            ElseIf keepLog Then
                If Not wasOn OrElse Not observed.Recording Then
                    If TraceCoordinator.ShuttingDown Then
                        Tracing.TraceLine(
                            "ApplyDiagnosticLogSettings: the log was not turned on — exit is committed",
                            TraceLevel.Warning)
                    Else
                        Tracing.TheSwitch.Level = DiagnosticsSettings.TraceLevel
                        Dim opened As TraceTransitionResult = TraceCoordinator.Begin(
                            BootTraceFileName, DiagnosticsSettings.TraceLevel, asDetailedCapture:=False)
                        ReportTraceTransition(opened)
                        If opened.TracingOn Then
                            Tracing.TraceLine($"Diagnostic log turned on at {Tracing.TheSwitch.Level}")
                            TraceCaptureStateMarker()
                        End If
                    End If
                Else
                    Tracing.TraceLine($"Diagnostic log detail is now {Tracing.TheSwitch.Level}", TraceLevel.Info)
                    Tracing.TheSwitch.Level = DiagnosticsSettings.TraceLevel
                    ' Level changed mid-session, so the state line at the top of
                    ' this file is stale. Re-stamp: the last CaptureState line
                    ' in a file is the one a reader trusts.
                    TraceCaptureStateMarker()
                End If
            ElseIf wasOn Then
                Tracing.TraceLine("Diagnostic log turned off by the operator")
                Dim closed As TraceTransitionResult = TraceCoordinator.TryArchive(
                    New TraceArchiveRequest With {
                        .Expected = observed.Handle,
                        .OperationId = Guid.NewGuid(),
                        .Outcome = TraceSessionOutcome.CleanExit,
                        .OutcomeDetail = "User turned diagnostic log off",
                        .Resume = TraceResumeIntent.None
                    })
                ReportTraceTransition(closed)
            End If
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try

        RaiseDiagnosticLogStateChanged()
    End Sub

    ''' <summary>
    ''' Apply a changed "record the meter stream" choice immediately and persist
    ''' it — same intent semantics as ApplyDiagnosticLogSettings, separate sub
    ''' because it governs a different thing: not how much the app records about
    ''' ITSELF, but whether the radio's continuous meter readings go into the
    ''' log at all (coalesced, one line per meter per second — MeterTraceStream
    ''' holds the design and the 2026-08-21 numbers that forced it).
    '''
    ''' The transition is traced unconditionally, in both directions: a reader
    ''' of the file needs to know that meter lines stopping mid-session means
    ''' the operator turned them off, not that the meters died.
    ''' </summary>
    ''' <summary>
    ''' Turn the spoken-output transcript on or off for this session, and
    ''' remember the choice.
    ''' </summary>
    ''' <remarks>
    ''' The diagnostic log records what the program DID. This records what the
    ''' operator HEARD — every spoken message with its verbosity and origin,
    ''' every earcon, every CW notification, one JSON line each. When somebody
    ''' can reproduce a problem with what the app said, that is the evidence,
    ''' and nothing else in a problem report carries it.
    '''
    ''' Applied live rather than at next start: Configure closes any open
    ''' transcript and opens a fresh one, writing the session-start marker. So
    ''' the operator turns it on, reproduces the fault, and the file is already
    ''' waiting — which is the whole point, and the opposite of asking somebody
    ''' to restart before they can capture what just happened.
    ''' </remarks>
    ''' <summary>
    ''' Settings, Diagnostics: what happens to an older crash report nobody has
    ''' sent or dismissed (#181). Saved at once, like the other switches on the
    ''' tab; the next retention pass follows it.
    ''' </summary>
    Friend Sub ApplyCrashRetentionSetting(value As Integer)
        DiagnosticsSettings.UnresolvedCrashRetention = CInt(Radios.CrashReportStore.PolicyFrom(value))
        If Not DiagnosticsSettings.Save(BaseConfigDir) Then
            Radios.OperationFailure.Report(Radios.FailureKind.SettingNotSaved,
                "Your crash report setting could not be saved",
                "The change is in effect right now, but it will not be there the next time you start JJ Flexible Radio Access. " &
                "Something stopped the settings file from being written.")
        End If
        Tracing.TraceLine("CrashRetention: unresolved reports past their grace = " &
                          CType(DiagnosticsSettings.UnresolvedCrashRetention, Radios.UnresolvedCrashRetention).ToString())
    End Sub

    Friend Sub ApplySpokenTranscriptSetting(record As Boolean)
        DiagnosticsSettings.RecordSpokenOutput = record
        ' Render is left exactly as it is: this switch decides whether output is
        ' WRITTEN DOWN, never whether it is heard. Silencing the app from a
        ' diagnostics checkbox would be a trap.
        Radios.OutputChannelRecorder.Configure(
            Radios.OutputChannelRecorder.RenderEnabled, record, Nothing)
        If Not DiagnosticsSettings.Save(BaseConfigDir) Then
            Radios.OperationFailure.Report(Radios.FailureKind.SettingNotSaved,
                "Your spoken transcript setting could not be saved",
                "The change is in effect right now, but it will not be there the next time you start JJ Flexible Radio Access. " &
                "Something stopped the settings file from being written.")
        End If
        Try
            Tracing.TraceLine("SpokenTranscript: recording=" & If(record, "on", "off"))
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        RaiseDiagnosticLogStateChanged()
    End Sub

    Friend Sub ApplyMeterStreamSetting(record As Boolean)
        DiagnosticsSettings.RecordMeterStream = record
        Radios.MeterTraceStream.Enabled = record
        If Not DiagnosticsSettings.Save(BaseConfigDir) Then
            Radios.OperationFailure.Report(Radios.FailureKind.SettingNotSaved,
                "Your meter stream setting could not be saved",
                "The change is in effect right now, but it will not be there the next time you start JJ Flexible Radio Access. " &
                "Something stopped the settings file from being written.")
        End If
        Try
            Tracing.TraceLine("MeterStream: recording=" & If(record, "on", "off"))
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        RaiseDiagnosticLogStateChanged()
    End Sub

    ''' <summary>
    ''' One sentence that answers "what is being recorded, at what detail, and
    ''' is a capture running" — the question the old dialog could not answer.
    ''' Used by the Diagnostics tab's status line and by the Command Finder
    ''' command's spoken confirmation, so the two cannot disagree.
    ''' </summary>
    Friend Function DescribeDiagnosticLogState() As String
        Try
            ' The recording-health sentence rides on the end of whatever the
            ' state sentence is (Sprint 45 Track H7, Astra's ruling): an earlier
            ' recording waiting on recovery, or a sink that failed, is said here
            ' — read from the same retained state the problem-report bundle and
            ' the drop result read — rather than only in a trace that may be
            ' the very file that failed. Empty when there is nothing to say.
            Dim health As String = ""
            Try
                health = Radios.RecordingHealthNotice.StatusSentence(TraceRecordingHealth.Snapshot())
            Catch
            End Try

            If DetailedCaptureRunning Then
                Return $"Detailed capture in progress, started {FormatClock(_captureStartedLocal.Value)}.{health}"
            End If
            ' Recording, not the emission gate: the operator is asking whether
            ' anything is being written down, and after the boundary took over
            ' file ownership those became different questions.
            If Not DiagnosticsSettings.KeepDiagnosticLog OrElse Not TraceCoordinator.Recording Then
                ' "Off" only when it is off by choice. A log the operator keeps
                ' that is NOT being written is a failure, and the health
                ' sentence above already says so; do not also call it off.
                If DiagnosticsSettings.KeepDiagnosticLog AndAlso
                   TraceRecordingHealth.Snapshot().SinkState = TraceSinkState.Failed Then
                    Return health.TrimStart()
                End If
                Return $"Diagnostic log is off.{health}"
            End If
            Dim since As String = ""
            Try
                Dim session As TraceSession = TraceSessionContext.Current
                If session IsNot Nothing Then
                    since = $", running since {FormatClock(session.BootTimeUtc.ToLocalTime())}"
                End If
            Catch
            End Try
            Return $"Diagnostic log is on at {DiagnosticsSettings.DetailWord} detail{since}. No capture in progress.{health}"
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            Return "Diagnostic log state is not available."
        End Try
    End Function

    ''' <summary>Local clock in the app's spoken style, e.g. "8:14 PM".</summary>
    Friend Function FormatClock(moment As Date) As String
        Return moment.ToString("h:mm tt")
    End Function

    ''' <summary>
    ''' "under a minute", "about 1 minute", "about 3 minutes". The "about"
    ''' lives HERE, not in the sentence that frames this, because the frame
    ''' used to say "about {duration}" and the short case then assembled to
    ''' "about under a minute" — heard by Noel 2026-09-22 on a short capture.
    ''' </summary>
    Private Function DescribeMinutes(minutes As Integer) As String
        If minutes <= 0 Then Return Radios.Lexicon.Get("logging.time.under_a_minute")
        Return If(minutes = 1, Radios.Lexicon.Get("logging.time.minutes_one",
            ("minutes", minutes)), Radios.Lexicon.Get("logging.time.minutes_many",
            ("minutes", minutes)))
    End Function

    ''' <summary>
    ''' Speak a diagnostics message at Critical verbosity. Every action in this
    ''' surface speaks its outcome (no-silent-keystrokes), and these are all
    ''' user-initiated, so none of them is chatter.
    ''' </summary>
    Friend Sub SpeakDiagnostics(msg As String)
        Try
            Radios.ScreenReaderOutput.Speak(msg, VerbosityLevel.Critical)
        Catch
        End Try
    End Sub

    ''' <summary>
    ''' Close the current session and open a fresh one at the standing level.
    ''' Used where something has to release the live file for a moment — the
    ''' problem-report bundler above all — so that the log resumes instead of
    ''' staying dead for the rest of the session.
    ''' </summary>
    ''' <remarks>
    ''' <para><b>Refused once exit is committed.</b> A log restarted during
    ''' teardown is a file the process is about to abandon, which the next boot
    ''' reads as a killed session.</para>
    ''' </remarks>
    Friend Sub RestartDiagnosticLog(reason As String)
        Try
            If Not DiagnosticsSettings.KeepDiagnosticLog Then Return
            If TraceCoordinator.ShuttingDown Then
                Tracing.TraceLine($"RestartDiagnosticLog ({reason}): refused — exit is committed",
                                  TraceLevel.Warning)
                Return
            End If
            If TraceCoordinator.Recording Then Return ' already running; nothing to restart
            Tracing.TheSwitch.Level = If(DetailedCaptureRunning, TraceLevel.Verbose, DiagnosticsSettings.TraceLevel)
            Dim opened As TraceTransitionResult = TraceCoordinator.Begin(
                BootTraceFileName, Tracing.TheSwitch.Level, asDetailedCapture:=False)
            ReportTraceTransition(opened)
            If Not opened.TracingOn Then Return
            Tracing.TraceLine($"Diagnostic log resumed ({reason}) at {Tracing.TheSwitch.Level}")
            TraceCaptureStateMarker()
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        RaiseDiagnosticLogStateChanged()
    End Sub

    ''' <summary>
    ''' True when the session recording right now is the one named.
    '''
    ''' <para><b>It is no longer a guard, and that is the point.</b> Asking this
    ''' and then archiving was check-then-act: another caller could replace the
    ''' session between the question and the answer's use, which is #612. The
    ''' ownership comparison now happens INSIDE the boundary, against the handle
    ''' the caller carried. This remains only as a read for anything that wants
    ''' to describe the world, never as permission to act on it.</para>
    ''' </summary>
    Friend Function CurrentTraceSessionIs(sessionId As Guid) As Boolean
        Dim session As TraceSession = TraceSessionContext.Current
        Return session IsNot Nothing AndAlso session.SessionId.Equals(sessionId)
    End Function

    ''' <summary>
    ''' Archive the session that was recording when the RADIO's connection dropped,
    ''' then get back to recording. Returns the full path of the archive, or
    ''' Nothing — including when that session has already gone, which is a
    ''' refusal rather than a failure and is traced as one.
    '''
    ''' <para>Installed as <see cref="Radios.CaptureArchive.ArchiveHook"/> and called
    ''' from a worker thread, never the UI thread — see that class for why the
    ''' drop path must not block on a zip.</para>
    '''
    ''' <para><b>The standing log is restarted deliberately.</b> Archiving turns
    ''' Tracing off, and a session that archives and stops recording leaves the
    ''' rest of the evening — the reconnect, the second drop, whatever the
    ''' operator does next — with no record at all. That would trade one piece
    ''' of evidence for all the others.</para>
    '''
    ''' <para><b>A detailed capture that was running is ENDED, not resumed.</b>
    ''' Its session has just been archived, so DetailedCaptureRunning has to
    ''' stop being true or the Diagnostics tab and the running-cost register
    ''' both describe a capture that no longer exists — and Stop would then try
    ''' to archive a session that is not there. The standing log picks up at the
    ''' operator's standing detail; the capture they started is closed, archived
    ''' and named in the window they are about to be shown.</para>
    ''' </summary>
    Friend Function ArchiveCaptureForConnectionDrop(request As Radios.CaptureArchiveRequest) As Radios.CaptureArchiveResult
        Dim outcome As New Radios.CaptureArchiveResult()
        If request Is Nothing Then Return outcome
        Try
            Dim expected As TraceSessionHandle = TryCast(request.ExpectedSession, TraceSessionHandle)

            ' One transition. The ownership comparison, the terminal records,
            ' the file's closure and detachment, the capture's running state and
            ' the successor all happen inside the boundary — so a Stop, another
            ' capture, a log toggle or an exit arriving in between is refused
            ' rather than half-applied. The partial meter line rides along as a
            ' terminal record, which is what stops it landing in a successor's
            ' log (#618).
            ' The window travels as a record WITH ITS KIND (#625): the writer
            ' that rendered it said what it is, and the boundary hands that on
            ' so the archived file introduces the line where it first appears.
            Dim lines As New List(Of TraceRecord)
            If request.PartialMeterLine IsNot Nothing AndAlso Not String.IsNullOrEmpty(request.PartialMeterLine.Text) Then
                lines.Add(request.PartialMeterLine)
            End If

            Dim result As TraceTransitionResult = TraceCoordinator.TryArchive(
                New TraceArchiveRequest With {
                    .Expected = expected,
                    .OperationId = request.DropOperationId,
                    .Outcome = TraceSessionOutcome.ConnectionDropped,
                    .OutcomeDetail = request.OutcomeDetail,
                    .TerminalLines = lines,
                    .Resume = TraceResumeIntent.Standing
                })

            ReportTraceTransition(result)
            outcome.ArchivedSessionId = result.Ticket?.SessionId
            outcome.SuccessorOpened = result.SuccessorOpened
            outcome.SuccessorRecording = result.TracingOn
            outcome.RecoveryRecordFailed = result.PendingRecordFailed
            outcome.TailUncertain = result.TailUncertain
            outcome.SinkFailedBeforeDrop = result.SinkFailedBeforeArchive
            ' Which kind of recording this was, for the window's wording (#625).
            outcome.EndedDetailedCapture = result.EndedDetailedCapture
            outcome.Refused = Not result.Owned
            outcome.RefusalReason = If(result.Owned, Nothing, result.Explanation)

            If Not result.Owned Then Return outcome

            ' The recovery failure, if any, has ALREADY been published to the
            ' health model by the boundary — after the gate was released and
            ' before the ticket was queued — so the operator's surface carries
            ' it before the five-minute wait below starts. Nothing here gates a
            ' failure notice on an archive path existing (Astra's ruling).

            ' The completed-capture slot already belongs to the capture this drop
            ' ended: it was claimed when that capture started. Nothing to set.
            If result.EndedDetailedCapture Then RaiseDiagnosticLogStateChanged()

            If result.TracingOn Then
                Tracing.TraceLine("Diagnostic log resumed after the radio's connection dropped")
                TraceCaptureStateMarker()
                RaiseDiagnosticLogStateChanged()
            End If

            ' The operator is only ever offered a path that exists. Accepted
            ' means the bytes were detached and queued; a committed archive is
            ' what supports a path, and this runs on the archive worker so waiting
            ' for it costs the UI nothing.
            Dim completion As TraceArchiveCompletion = AwaitArchive(result.Ticket, DropArchiveWait)
            If completion IsNot Nothing AndAlso completion.ArchiveCommitted Then
                outcome.ArchivePath = completion.ArchiveFullPath
                If result.EndedDetailedCapture AndAlso
                   TraceCoordinator.RecordCaptureArchive(result.EndedCaptureId, completion.ArchiveFullPath) Then
                    RaiseDiagnosticLogStateChanged()
                End If
            Else
                outcome.RawRetainedPath = If(completion IsNot Nothing, completion.RawPath, result.Ticket.SourcePath)
                Tracing.TraceLine(
                    "ArchiveCaptureForConnectionDrop: the session was detached to " & outcome.RawRetainedPath &
                    " but no archive is committed yet — the raw trace is retained",
                    TraceLevel.Warning)
            End If
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        Return outcome
    End Function

    ''' <summary>
    ''' How long the drop archive waits for its own zip before telling the operator
    ''' there is no path yet. Generous because it runs on a background worker
    ''' and a capture can be large; bounded because a stalled disk must not
    ''' leave the notice hanging forever.
    ''' </summary>
    Private ReadOnly DropArchiveWait As TimeSpan = TimeSpan.FromMinutes(5)

    ''' <summary>Wait for a ticket's completion, bounded. Never throws; a
    ''' timeout returns Nothing, which is "not committed", not "failed".</summary>
    Private Function AwaitArchive(ticket As TraceArchiveTicket, budget As TimeSpan) As TraceArchiveCompletion
        If ticket?.Completion Is Nothing Then Return Nothing
        Try
            If ticket.Completion.Wait(budget) Then Return ticket.Completion.Result
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        Return Nothing
    End Function

    ''' <summary>
    ''' Close whichever trace session is open and let its archive be made.
    ''' Kept as the name both shutdown hooks already use; the work is
    ''' <see cref="FinalizeTraceForShutdown"/>'s. Idempotent — if no session is
    ''' active, no-op, and if one hook has already archived, the other gets that
    ''' hook's ticket rather than archiving again.
    ''' </summary>
    ''' <param name="outcome">Outcome tag for the manifest entry. Defaults to clean_exit.</param>
    ''' <param name="detail">Optional outcome detail string.</param>
    Friend Sub ArchiveCurrentTraceSession(Optional outcome As String = Nothing, Optional detail As String = Nothing)
        FinalizeTraceForShutdown(If(outcome, TraceSessionOutcome.CleanExit), detail)
    End Sub

    ''' <summary>
    ''' Close whichever session remains, for good, and let the queued archives
    ''' finish within one bounded budget.
    '''
    ''' <para><b>This is the one caller with authority over a session it did not
    ''' name</b>, because process shutdown intentionally closes all recording —
    ''' and it says so to the boundary rather than implementing that authority
    ''' as an unlocked read of the current pointer followed by a generic helper,
    ''' which is what #612 actually was. Both exit hooks share one operation id,
    ''' so the second one gets the first one's ticket and repeats nothing.</para>
    '''
    ''' <para><b>One budget, applied to final files as well as rotation
    ''' parts.</b> The old path compressed the final file synchronously — no
    ''' bound at all — and then waited up to thirty seconds for the rotation
    ''' workers, so the unbounded half was the big one. Both go through one
    ''' worker now. If the budget expires, the pending raw files and their
    ''' records stay exactly where they are, the next boot finishes them, and
    ''' nothing claims an archive exists. A timeout must never try to cancel a
    ''' file write by deleting its source.</para>
    ''' </summary>
    Friend Sub FinalizeTraceForShutdown(outcome As String, detail As String)
        Try
            Dim result As TraceTransitionResult = TraceCoordinator.FinalizeShutdown(outcome, detail)
            ' Reported through the trace only if something is still listening;
            ' after a successful archive nothing is, which is correct — the lines
            ' would have nowhere to land but a file that is already closed.
            ReportTraceTransition(result)
            If Not TraceCoordinator.DrainArchives(ShutdownArchiveBudget) Then
                ' Not a failure to report to the operator: the evidence is
                ' retained and recorded, and the next boot picks it up.
                Tracing.ErrTraceOnly(New TimeoutException(
                    "Trace archives were still compressing when the shutdown budget expired; " &
                    "their raw files and pending records are retained for the next launch."))
            End If
        Catch ex As Exception
            ' Trace-only: this runs during shutdown, where a modal dialog
            ' carrying a raw framework message is the worst possible outcome.
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' The whole archive backlog's budget at exit. Thirty seconds was the old
    ''' bound on rotation parts alone; it now covers the final file too, which
    ''' used to be unbounded.
    ''' </summary>
    Private ReadOnly ShutdownArchiveBudget As TimeSpan = TimeSpan.FromSeconds(30)

    ''' <summary>
    ''' Plain-text trace retention window in days. After this many days, the
    ''' stamp-named .txt files at BaseConfigDir get pruned at next boot; the
    ''' LZMA .zip archives in TraceArchiveDir keep their full 30-day retention.
    ''' Rationale: testers and screen-reader users open plain text in Notepad
    ''' directly; the .zip is the durable record but needs 7-Zip to extract.
    ''' 1 day balances "emergent crashes are directly readable" against
    ''' "AppData stays tidy."
    ''' </summary>
    Private Const PlainTextTraceRetentionDays As Integer = 1

    ''' <summary>
    ''' After SessionArchive.ArchiveSession compresses a trace, rename the
    ''' plain-text source to a stamp-named sibling so the next session opens
    ''' a fresh JJFlexRadioTrace.txt but the just-archived plain text remains
    ''' directly readable in Notepad / NVDA / JAWS. Solves the Sprint 29
    ''' Track A regression where deleteSourceAfter=True removed the testers'
    ''' familiar JJFlexRadioTrace.txt workflow. Stamp uses the session's boot
    ''' time so the filename matches the .zip manifest entry. Collision-safe
    ''' (appends -1, -2, ... if multiple sessions share a boot second).
    ''' On failure the source is deleted as a last resort so the next session
    ''' isn't blocked from opening a clean trace file.
    ''' </summary>
    Private Sub RenameTraceToStamped(tracePath As String, bootTimeUtc As DateTime)
        ' deleteOnFailure stays True HERE and nowhere else: this caller is past a
        ' successful archive, so the plain text is a convenience copy and the
        ' durable evidence is already in the zip. The boundary's own detach runs
        ' BEFORE anything is compressed and must never delete.
        Dim target As String = TraceFileNaming.StampedPath(tracePath, bootTimeUtc)
        Dim failure As String = Nothing
        If TraceFileNaming.Detach(tracePath, target, deleteOnFailure:=True, failure:=failure) Is Nothing _
           AndAlso Not String.IsNullOrEmpty(failure) Then
            Tracing.ErrTraceOnly(New IOException(failure))
        End If
    End Sub

    ''' <summary>
    ''' Rename a closed trace segment to the part-file name its chain uses, so
    ''' the clean-exit tail (and an adopted killed tail) lands beside the parts
    ''' rotation already produced. Same shape rotation itself uses:
    ''' "&lt;stem&gt;-&lt;boot stamp&gt;-part-NNN.txt". Returns the new path, or
    ''' empty on failure.
    ''' </summary>
    Private Function RenameTraceToStampedPart(tracePath As String, bootTimeUtc As DateTime, partNumber As Integer) As String
        Dim target As String = TraceFileNaming.StampedPartPath(tracePath, bootTimeUtc, partNumber)
        Dim failure As String = Nothing
        Dim moved As String = TraceFileNaming.Detach(tracePath, target, deleteOnFailure:=False, failure:=failure)
        If moved Is Nothing Then
            If Not String.IsNullOrEmpty(failure) Then Tracing.ErrTraceOnly(New IOException(failure))
            Return String.Empty
        End If
        Return moved
    End Function

    ''' <summary>
    ''' Archive part files left in AppData by a previous run. Rotation hands each
    ''' closed part to a background compressor; if the app is killed (or exits)
    ''' before that finishes, the plain-text part survives but has no manifest
    ''' entry — and the 24h plain-text sweep would eventually delete unread
    ''' evidence. This closes that hole at boot.
    '''
    ''' <para><b>Delegated to <c>JJTrace.TraceLeftoverAdoption</c> in Sprint 45
    ''' Track H7, and the rule changed with the move.</b> The old body here made
    ''' a NEW TraceSession per boot stamp, marked it <c>killed</c>, and handed
    ''' back whichever chain had the newest stamp so the live leftover could be
    ''' attached to it. Astra's ruling on the pending-record failure found both
    ''' wrong: a sidecarless part is not evidence of a killed session — since
    ''' Track H6 it is exactly what a FAILED pending-record write leaves, on a
    ''' session whose real outcome may have been <c>connection_dropped</c> —
    ''' and a live file joined to a chain "solely because that chain has the
    ''' newest filename timestamp" is a guess. The parts are now filed as
    ''' ORPHANED evidence (outcome unknown, an inventory identity the manifest
    ''' marks as such), and the live leftover is joined to a chain only when
    ''' its own continuation header names a part of that chain.</para>
    '''
    ''' Returns the chain the still-present live trace CONTINUES, by its own
    ''' header — the caller attaches that trace as the chain's final part — or
    ''' Nothing.
    ''' </summary>
    Private Function ArchiveLeftoverTraceChains(liveTracePath As String) As LeftoverChainAdoption
        Try
            Dim chains As IReadOnlyList(Of LeftoverChainAdoption) =
                TraceLeftoverAdoption.AdoptLeftoverParts(BaseConfigDir, LiveTraceStem, TraceArchiveDir)
            If chains.Count > 0 Then
                Dim filed As Integer = 0
                For Each chain In chains
                    filed += chain.Archived
                Next
                Tracing.TraceLine(
                    $"ArchiveLeftoverTraceChains: {chains.Count} chain(s) of leftover parts from earlier runs, " &
                    $"{filed} part(s) filed as orphaned evidence under inventory identities — their session and outcome are not known",
                    TraceLevel.Warning)
            End If
            ' Only claim the live leftover for a chain when there IS a live
            ' leftover, and only by the file's own word.
            If String.IsNullOrEmpty(liveTracePath) Then Return Nothing
            Return TraceLeftoverAdoption.ChainForLiveLeftover(chains, liveTracePath)
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' Prune stamp-named plain-text trace files older than retentionDays. Only
    ''' files matching DailyTraceFilePrefix &amp; "-*.txt" are considered — the
    ''' live JJFlexRadioTrace.txt (no hyphen) is left alone, as is the legacy
    ''' JJFlexRadioTraceOld.txt, and the no-hyphen daily-trace files created by
    ''' StartDailyTraceIfEnabled (those have their own ArchiveOldDailyTraces).
    ''' The compressed .zip archives in TraceArchiveDir are not touched here.
    '''
    ''' Rotation parts ("&lt;stem&gt;-&lt;stamp&gt;-part-NNN.txt") share this
    ''' shape and age out on the same 24h convenience window — the .zip in the
    ''' archive is the durable copy of every part, so nothing is lost. The second
    ''' pattern covers instance 2+ ("JJFlexRadio2Trace-..."), whose stem doesn't
    ''' match DailyTraceFilePrefix and would otherwise accumulate forever.
    ''' </summary>
    Private Sub PrunePlainTextTracesOlderThan(retentionDays As Integer)
        If retentionDays <= 0 Then Return
        Try
            If Not Directory.Exists(BaseConfigDir) Then Return
            Dim nowUtc As DateTime = DateTime.UtcNow
            ' Asked once, not once per file. A file no archive holds is still the
            ' only copy of its evidence — a trace whose pending record could not
            ' be written is exactly that — so it is kept for as long as an archive
            ' itself would be (Sol's review of H3, finding 4).
            Dim archived As HashSet(Of String) = SessionArchive.ArchivedSourceNames(TraceArchiveDir)
            Dim keptUnarchived As Integer = 0
            Dim reHomed As Integer = 0
            Dim patterns As New List(Of String) From {$"{DailyTraceFilePrefix}-*.txt"}
            Dim instanceStem As String = $"{LiveTraceStem}-*.txt"
            If Not patterns.Contains(instanceStem) Then patterns.Add(instanceStem)

            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each pattern As String In patterns
                For Each path As String In Directory.GetFiles(BaseConfigDir, pattern)
                    If Not seen.Add(path) Then Continue For
                    ' Three reasons to leave a plain-text trace alone past its day:
                    ' somebody is bundling it right now, it is a detached file whose
                    ' archive has not been committed yet, or no archive holds it at
                    ' all. Each way, deleting it destroys the only copy of evidence
                    ' somebody is still counting on. The rule lives in one place.
                    Try
                        Dim fi As New FileInfo(path)
                        Select Case TraceArchiveWorker.ClassifyPlainTextTrace(
                                path, fi.LastWriteTimeUtc, nowUtc, retentionDays, archived)
                            Case PlainTextTraceVerdict.Delete
                                File.Delete(path)
                            Case PlainTextTraceVerdict.KeptBecauseUnarchived
                                keptUnarchived += 1
                            Case PlainTextTraceVerdict.FollowsArchive
                                ' A late-evidence file beside a raw trace whose archive has
                                ' committed. It belongs beside that archive, where the zip's
                                ' delete, prune and KeptForever cover it, and is carried there
                                ' rather than aged out here (Sol's review of H10, blocker 3).
                                If SessionArchive.ReHomeLateEvidence(TraceArchiveDir, path) Then reHomed += 1
                        End Select
                    Catch ex As Exception
                        Tracing.ErrTraceOnly(ex)
                    End Try
                Next
            Next
            If keptUnarchived > 0 Then
                Tracing.TraceLine(
                    $"PrunePlainTextTracesOlderThan: kept {keptUnarchived} plain-text trace(s) past the " &
                    $"{retentionDays}-day window because no archive holds them — they are the only copy",
                    TraceLevel.Warning)
            End If
            If reHomed > 0 Then
                Tracing.TraceLine(
                    $"PrunePlainTextTracesOlderThan: moved {reHomed} late-evidence file(s) from beside their raw " &
                    "trace to beside its committed archive, so they live and die with it",
                    TraceLevel.Info)
            End If
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>
    ''' Archive maintenance at app boot: reconcile manifest with disk (drop entries
    ''' whose archive file is gone) and prune entries older than the retention window
    ''' (default 30 days per spec). Cheap idempotent housekeeping; safe to call before
    ''' any trace work begins. Also prunes stamp-named plain-text traces older than
    ''' PlainTextTraceRetentionDays.
    ''' </summary>
    Friend Sub TraceArchiveBootMaintenance()
        Try
            ' FIRST, before anything reconciles or prunes: finish the archives a
            ' previous run detached and never committed. Compression moved out
            ' of the teardown, so a process can end between "the bytes were
            ' detached" and "the archive was committed" — and a raw file with no
            ' manifest entry is exactly what the reconcile and the plain-text
            ' sweep would otherwise tidy away unread. Each pending record names
            ' its own session and part, so this retries them without inventing a
            ' new session and deduplicates against what is already in the
            ' manifest.
            Dim pending As Integer = TraceArchiveWorker.RecoverPending(BaseConfigDir)
            If pending > 0 Then
                Tracing.TraceLine(
                    $"TraceArchiveBootMaintenance: {pending} archive(s) from a previous run were detached but never committed — requeued",
                    TraceLevel.Info)
            End If
            SessionArchive.Reconcile(TraceArchiveDir)
            SessionArchive.PruneOlderThan(TraceArchiveDir, SessionArchive.DefaultRetentionDays)
            ' Order matters: adopt leftover parts into the archive BEFORE the
            ' plain-text sweep can delete them. Rotation is what creates parts,
            ' so this only finds anything after a run that rotated and then died
            ' before its background compression finished.
            ArchiveLeftoverTraceChains(Nothing)
            PrunePlainTextTracesOlderThan(PlainTextTraceRetentionDays)
            ' One-release sunset sweep for the retired daily-trace files.
            ArchiveOldDailyTraces()
            ' Crash dumps get the same boot-time housekeeping the trace archive
            ' has had since Sprint 29 — without it the Errors folder grew by a
            ' full-memory dump per crash, forever.
            PruneCrashReports()
            ' Downloaded firmware images are a pure cache. Nothing ever removed
            ' them, and on the developer's own machine they had reached 369 MB.
            PruneFirmwareCache(DiagnosticsSettings.FirmwareCacheDays)
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
    End Sub

    ''' <summary>The folder downloaded radio firmware images land in.</summary>
    Friend ReadOnly Property FirmwareCacheDir As String
        Get
            Return Path.Combine(BaseConfigDir, "firmware")
        End Get
    End Property

    ''' <summary>
    ''' Age out downloaded firmware images. Safe to be aggressive here in a way
    ''' it is NOT safe to be with crash dumps: a firmware image is re-downloadable
    ''' by definition, so the worst case is one download, whereas a deleted dump
    ''' is evidence that cannot be recreated. Returns bytes reclaimed.
    ''' Never throws — housekeeping must not take the app down.
    ''' </summary>
    Friend Function PruneFirmwareCache(retentionDays As Integer) As Long
        Dim freed As Long = 0
        Try
            If retentionDays <= 0 Then Return 0
            If Not Directory.Exists(FirmwareCacheDir) Then Return 0
            Dim cutoffUtc As DateTime = DateTime.UtcNow.AddDays(-retentionDays)
            For Each path As String In Directory.GetFiles(FirmwareCacheDir, "*", SearchOption.AllDirectories)
                Try
                    Dim fi As New FileInfo(path)
                    If fi.LastWriteTimeUtc < cutoffUtc Then
                        Dim len As Long = fi.Length
                        fi.Delete()
                        freed += len
                    End If
                Catch
                    ' A locked image just stays; the next boot retries.
                End Try
            Next
            If freed > 0 Then
                Tracing.TraceLine(
                    $"PruneFirmwareCache: reclaimed {freed \ (1024 * 1024)} MB of downloaded firmware older than {retentionDays} days",
                    TraceLevel.Info)
            End If
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        Return freed
    End Function

    ''' <summary>
    ''' Total bytes under a folder, recursively. Best-effort; unreadable files
    ''' are skipped rather than aborting the walk.
    ''' </summary>
    Friend Function FolderSizeBytes(dir As String) As Long
        Dim total As Long = 0
        Try
            If String.IsNullOrEmpty(dir) OrElse Not Directory.Exists(dir) Then Return 0
            For Each path As String In Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                Try
                    total += New FileInfo(path).Length
                Catch
                End Try
            Next
        Catch
        End Try
        Return total
    End Function

    ''' <summary>
    ''' Human size for speech and labels. "About 2.2 gigabytes" reads far better
    ''' than a byte count, and the operator hearing this has no way to see a
    ''' folder listing.
    ''' </summary>
    Friend Function DescribeBytes(bytes As Long) As String
        If bytes < 1024 Then Return Radios.Lexicon.Get("logging.size.bytes", ("value", bytes))
        If bytes < 1024L * 1024 Then Return Radios.Lexicon.Get("logging.size.kilobytes", ("value", bytes \ 1024))
        If bytes < 1024L * 1024 * 1024 Then Return Radios.Lexicon.Get("logging.size.megabytes", ("value", bytes \ (1024L * 1024)))
        Return Radios.Lexicon.Get("logging.size.gigabytes", ("value", (bytes / (1024.0 * 1024 * 1024)).ToString("F1")))
    End Function

    ''' <summary>
    ''' What the settings folder is costing, broken down by what it is costing
    ''' it ON. Nothing in the app ever mentioned any of this, which lands
    ''' hardest on the operator least able to notice a folder quietly growing.
    ''' </summary>
    Friend Function DescribeDiagnosticStorage() As String
        Try
            Dim errorsDir As String = Path.Combine(BaseConfigDir, "Errors")
            Dim crashBytes As Long = FolderSizeBytes(errorsDir)
            Dim firmwareBytes As Long = FolderSizeBytes(FirmwareCacheDir)
            Dim archiveBytes As Long = FolderSizeBytes(TraceArchiveDir)
            Dim looseBytes As Long = LoosePlainTextTraceBytes()
            Dim totalBytes As Long = FolderSizeBytes(BaseConfigDir)

            Return Radios.Lexicon.Get("logging.storage.summary",
                                      ("total", DescribeBytes(totalBytes)),
                                      ("crash", DescribeBytes(crashBytes)),
                                      ("firmware", DescribeBytes(firmwareBytes)),
                                      ("archive", DescribeBytes(archiveBytes)),
                                      ("loose", DescribeBytes(looseBytes)))
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            Return Radios.Lexicon.Get("logging.storage.unmeasurable")
        End Try
    End Function

    ''' <summary>
    ''' Every loose plain-text log file at the root of the settings folder —
    ''' the stamp-named siblings the live log leaves behind, plus rotation
    ''' parts. Excludes the live file itself.
    ''' </summary>
    Friend Function LoosePlainTextTraceFiles() As List(Of String)
        Dim result As New List(Of String)
        Try
            If Not Directory.Exists(BaseConfigDir) Then Return result
            Dim live As String = BootTraceFileName
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each pattern As String In {$"{DailyTraceFilePrefix}-*.txt", $"{LiveTraceStem}-*.txt"}
                For Each path As String In Directory.GetFiles(BaseConfigDir, pattern)
                    If String.Equals(path, live, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If seen.Add(path) Then result.Add(path)
                Next
            Next
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
        End Try
        Return result
    End Function

    Friend Function LoosePlainTextTraceBytes() As Long
        Dim total As Long = 0
        For Each path As String In LoosePlainTextTraceFiles()
            Try
                total += New FileInfo(path).Length
            Catch
            End Try
        Next
        Return total
    End Function

    ''' <summary>
    ''' Delete every loose plain-text log file at the settings-folder root,
    ''' regardless of age. This is the MANUAL control Noel asked for, and the
    ''' "regardless of age" is the point: automatic pruning deliberately keeps
    ''' the last day, and the operator who just filled the disk with a Verbose
    ''' capture should not have to wait a day to get it back.
    '''
    ''' The compressed sessions in the Traces folder are NOT touched — they are
    ''' the durable copy, and every one of these files has one. So this reclaims
    ''' space without discarding evidence. Returns (filesRemoved, bytesFreed).
    ''' </summary>
    Friend Function DeleteLoosePlainTextTraces() As (Files As Integer, Bytes As Long)
        Dim files As Integer = 0
        Dim bytes As Long = 0
        For Each path As String In LoosePlainTextTraceFiles()
            Try
                Dim len As Long = New FileInfo(path).Length
                File.Delete(path)
                files += 1
                bytes += len
            Catch ex As Exception
                Tracing.ErrTraceOnly(ex)
            End Try
        Next
        Tracing.TraceLine(
            $"DeleteLoosePlainTextTraces: removed {files} file(s), {bytes} bytes", TraceLevel.Info)
        Return (files, bytes)
    End Function

    ''' <summary>
    ''' User-initiated trace archive prune. Removes entries + archive files older than
    ''' <paramref name="retentionDays"/> (or the default 30 if &lt;= 0). Returns the
    ''' number of entries pruned. Speaks the result so the user gets confirmation
    ''' (per project_no_silent_keystrokes_rule.md). Safe to call from any UI thread.
    ''' Per Sprint 29 Track A Phase 2; spec at memory/project_trace_persistence_design.md.
    ''' </summary>
    Friend Function PerformTraceArchivePrune(Optional retentionDays As Integer = 0) As Integer
        Dim days As Integer = If(retentionDays > 0, retentionDays, SessionArchive.DefaultRetentionDays)
        Dim pruned As Integer = 0
        Try
            pruned = SessionArchive.PruneOlderThan(TraceArchiveDir, days)
            Tracing.TraceLine($"PerformTraceArchivePrune: removed {pruned} entries older than {days} days", TraceLevel.Info)
        Catch ex As Exception
            Tracing.ErrTraceOnly(ex)
            Try
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("logging.trace.prune_failed"), VerbosityLevel.Critical)
            Catch
            End Try
            Return 0
        End Try

        Try
            Dim msg As String
            If pruned = 0 Then
                msg = Radios.Lexicon.Get("logging.trace.prune_none", ("days", days))
            Else
                msg = If(pruned = 1, Radios.Lexicon.Get("logging.trace.prune_one",
                    ("pruned", pruned), ("days", days)), Radios.Lexicon.Get("logging.trace.prune_many",
                    ("pruned", pruned), ("days", days)))
            End If
            Radios.ScreenReaderOutput.Speak(msg, VerbosityLevel.Critical)
        Catch
        End Try

        Return pruned
    End Function

    ''' <summary>
    ''' Whether the radio session is up and taking commands (#1364). A
    ''' read-only view of the WPF window's own flag, which PowerNowOn,
    ''' PowerNowOffInternal and UnwireRadioEvents keep. Until 2026-12-15 this
    ''' was a field of its own that nothing had set True since Phase 11.6
    ''' (2026-02-15) moved the writer to C#, so CW message keys, Start scan,
    ''' Use a saved scan, the knob's toggle and the full log form's frequency,
    ''' band and mode fill all did nothing. Never give it a setter: a second
    ''' copy is what broke.
    ''' </summary>
    Friend ReadOnly Property Power As Boolean
        Get
            Dim w = WpfMainWindow
            Return w IsNot Nothing AndAlso w.RadioPowerOn
        End Get
    End Property
    ''' <summary>
    ''' The file a detailed capture opened, recorded when it starts.
    '''
    ''' <para><b>Nothing reads it any more.</b> Its one reader was the
    ''' problem-report bundler, which attached it — and that was the defect:
    ''' the path names the LIVE file, so the bundle was copying a trace that
    ''' was being written while the zip was built. The bundler now attaches the
    ''' frozen snapshot the trace boundary hands it instead. Left in place
    ''' rather than deleted because removing a shared field is a merge-time
    ''' change, and reported as a candidate for removal.</para>
    ''' </summary>
    Friend LastUserTraceFile As String
    Friend WithEvents Operators As PersonalData = Nothing
    Friend WithEvents Knob As FlexKnob = Nothing
    ''' <summary>
    ''' (ReadOnly) the current operator
    ''' </summary>
    Friend ReadOnly Property CurrentOp As PersonalData.personal_v1
        Get
            Return Operators.CurrentItem
        End Get
    End Property
    ''' <summary>
    ''' ID of the current operator
    ''' </summary>
    Friend Property CurrentOpID As Integer
        Get
            Return Operators.CurrentID
        End Get
        Set(ByVal value As Integer)
            Operators.CurrentID = value
        End Set
    End Property
    Friend CurrentRig As FlexBase.RigData
    Friend CurrentRigID As Integer
    Friend WithEvents RigControl As FlexBase
    ''' <summary>
    ''' Current rig's open parameters.
    ''' </summary>
    Friend OpenParms As FlexBase.OpenParms
    Friend StationName As String

    ''' <summary>
    ''' Convenience accessor for the WPF MainWindow UserControl.
    ''' Used by VB.NET code that previously referenced Form1 directly.
    ''' Returns the WPF MainWindow instance from ApplicationEvents.
    ''' </summary>
    Friend ReadOnly Property WpfMainWindow As JJFlexWpf.MainWindow
        Get
            Return My.MyApplication.WpfMainWindow
        End Get
    End Property

    ''' <summary>
    ''' Convenience accessor for the ShellForm (WinForms host).
    ''' Used for window-level operations (Title, Activate, etc.).
    ''' </summary>
    Friend ReadOnly Property AppShellForm As ShellForm
        Get
            Return My.MyApplication.TheShellForm
        End Get
    End Property

    Friend Const HamqthLookupID As String = "JJRadio"
    Friend Const HamqthLookupPassword As String = "JJRadio"

    ''' <summary>
    ''' Create a new StationLookupWindow, passing current operator callbook settings.
    ''' WPF windows can't be reshown after closing, so create a new one each time.
    ''' </summary>
    Friend Function CreateStationLookupWindow() As JJFlexWpf.StationLookupWindow
        Dim source As String = ""
        Dim username As String = ""
        Dim password As String = ""
        Dim opCall As String = ""
        Dim opGrid As String = ""

        If CurrentOp IsNot Nothing Then
            source = If(CurrentOp.CallbookLookupSource, "")
            username = If(CurrentOp.CallbookUsername, "")
            password = If(CurrentOp.DecryptedCallbookPassword, "")
            opCall = If(CurrentOp.callSign, "")
            opGrid = If(CurrentOp.GridSquare, "")
        End If

        Return New JJFlexWpf.StationLookupWindow(source, username, password, opCall, opGrid)
    End Function

    ''' <summary>
    ''' Send a frequency string (in Hz) to the radio. Returns the parsed Hz
    ''' so the caller can drive boundary/sub-band checks against the
    ''' authoritative new value (RigControl.VirtualRXFrequency lags behind
    ''' a FlexLib round-trip and gave stale-band reads on Ctrl+F jumps).
    ''' Restored from pre-Sprint-24 KeyCommands.vb.
    ''' </summary>
    Friend Function WriteFreq(ByVal str As String) As Long
        Dim hz As Long = CLng(str)
        Tracing.TraceLine($"WriteFreq: input='{str}' parsed={hz} Hz", TraceLevel.Info)
        RigControl.Frequency = hz
        Dim display As String = RigControl.Callouts.FormatFreq(CULng(hz))
        If display IsNot Nothing AndAlso display.Length > 0 Then
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tune.tuned_to", ("display", display)), True)
        End If
        JJFlexWpf.EarconPlayer.ConfirmTone()
        Return hz
    End Function

    ''' <summary>
    ''' Show DX cluster. Placeholder — cluster UI requires reimplementation after key migration.
    ''' Until it is rebuilt (#828), the key says so rather than doing nothing in
    ''' silence (#829): a documented key that is silent makes the operator doubt
    ''' themselves, not the key.
    ''' </summary>
    Friend Sub ShowArCluster()
        Tracing.TraceLine("ShowArCluster: not yet reimplemented after key migration", TraceLevel.Warning)
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.cluster.not_available"),
            Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
            subject:=Radios.Speech.SpeechSubject.UnbuiltKey)
    End Sub

    ''' <summary>
    ''' W2 wattmeter.
    ''' </summary>
    Friend W2WattMeter As W2
    Friend W2ConfigFile As String
    Private W2ConfigFileBasename As String = "w2.xml"

    Friend Sub GetConfigInfo()
        myAssembly = Assembly.GetEntryAssembly
        myAssemblyName = myAssembly.GetName
        myVersion = myAssemblyName.Version
        BaseConfigDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) &
            "\" & InternalName

        ' A run can be pointed at a throwaway settings tree with JJFLEX_CONFIG_DIR.
        ' For automated runs and parallel agents: without it, every instance from
        ' every build reads and writes the operator's ONE live folder, which on
        ' 2026-08-21 is how a background agent rewrote his KeyDefs.xml.
        '
        ' Refusals are announced rather than swallowed. An override that was set
        ' but rejected means someone believes they are isolated while they are
        ' writing live settings, which is worse than either outcome by itself.
        BaseConfigDir = Radios.RadioConfig.ResolveStartupDirectory(
            BaseConfigDir,
            Environment.GetEnvironmentVariable(Radios.RadioConfig.ConfigDirOverrideVariable),
            UsingTemporaryConfigDir,
            ConfigDirRefusal)

        Try
            If Not Directory.Exists(BaseConfigDir) Then
                ' The welcome screen is for a first-run OPERATOR. A temporary
                ' tree is a fresh directory by definition, so prompting there
                ' would block every automated run on a dialog nobody can see.
                If Not UsingTemporaryConfigDir Then
                    ' show welcome screen.
                    Dim rslt As DialogResult
                    Do
                        rslt = Welcome.ShowDialog
                        If rslt = DialogResult.Abort Then
                            End
                        End If
                    Loop While rslt = DialogResult.Cancel
                End If
                Directory.CreateDirectory(BaseConfigDir)
            End If
        Catch ex As Exception
            Tracing.ErrMessageTrace(ex)
            Exit Sub
        End Try

        ProgramInstance = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Length

        ' Tell the trace subsystem where rotated parts get compressed to. MUST
        ' happen before any trace file opens: a live trace that rotates without
        ' an archive root keeps its part as plain text only. Set unconditionally
        ' (not inside the BootTrace branch) because a detailed capture can open a
        ' live trace with the standing log switched off.
        Tracing.RotationArchiveRootDir = TraceArchiveDir

        ' The diagnostic log's own settings, read before the log opens because
        ' they decide whether it opens at all. App-level by necessity: this runs
        ' long before an operator has been chosen, so a per-operator preference
        ' could never govern boot. Absent file = defaults = exactly the previous
        ' behaviour, so upgrading changes nobody's experience.
        DiagnosticsSettings = Radios.DiagnosticsConfig.Load(BaseConfigDir)
        ' The meter stream flag rides with the settings load: the flag lives as
        ' a static in Radios (FlexBase's handlers read it at meter rate on
        ' FlexLib's packet thread) and this is the one place boot knows what the
        ' operator chose. Off by default — see DiagnosticsConfig.RecordMeterStream.
        Radios.MeterTraceStream.Enabled = DiagnosticsSettings.RecordMeterStream
        WireDiagnosticsBridge()
        ' Immediately after the bridge, and for the same reason: this is the
        ' first moment the diagnostics settings are known, and every standing
        ' registration is a predicate over them (#253).
        WireRunningCostRegister()

        ' The debugger guard stays an AND-term: attach-time behaviour is
        ' unchanged, and the operator's KeepDiagnosticLog choice is the new
        ' half. This is the control that never existed for BootTrace.
        BootTrace = (Not Debugger.IsAttached) AndAlso DiagnosticsSettings.KeepDiagnosticLog
        ' The facts a terminal record needs, handed over as DATA before
        ' anything can archive. The boundary never calls back into this
        ' assembly to have a string formatted — that would take the
        ' framework's trace lock in the wrong order.
        '
        ' Set whether or not the standing log is on (#1057). A detailed
        ' capture started with the standing log off closes through the same
        ' terminal record, and while this sat inside the BootTrace block that
        ' record read "version=unknown app=".
        TraceCoordinator.AppIdentity = New TraceEnvironment With {
            .Instance = ProgramInstance,
            .AppVersion = If(myVersion IsNot Nothing, myVersion.ToString(), "unknown"),
            .AppPath = If(myAssembly IsNot Nothing, myAssembly.Location, String.Empty)
        }
        If BootTrace Then
            RotateBootTraceIfNeeded()
            TraceArchiveBootMaintenance()
            ' Boot detail level. Three sources, in increasing priority:
            '   1. Normal (Info) — the default this app has always used
            '   2. the operator's standing DetailLevel from Settings > Diagnostics
            '   3. JJFLEX_BOOT_TRACE_LEVEL=Verbose, per launch
            '
            ' Info is right for every day. Verbose adds every spoken utterance
            ' ("ScreenReaderOutput: Spoke '...'") and other high-frequency
            ' detail, which is what you need to answer "what exactly did it
            ' say" — and which no in-app control could give you on its own,
            ' because reaching any control means startup and connect have
            ' already happened. Noel hit exactly that wall on 2026-08-17
            ' chasing a stray SmartLink announcement that fires during connect.
            ' The environment variable stays for precisely that case.
            '
            ' Unrecognised values fall back rather than failing: a typo in an
            ' environment variable must not cost someone their diagnostic log.
            Dim bootLevel As TraceLevel = DiagnosticsSettings.TraceLevel
            Dim lvlRaw As String = Environment.GetEnvironmentVariable("JJFLEX_BOOT_TRACE_LEVEL")
            If Not String.IsNullOrWhiteSpace(lvlRaw) Then
                Dim parsed As TraceLevel
                If [Enum].TryParse(Of TraceLevel)(lvlRaw.Trim(), ignoreCase:=True, result:=parsed) Then
                    bootLevel = parsed
                End If
            End If
            Tracing.TheSwitch.Level = bootLevel
            TraceCoordinator.SetStandingIntent(DiagnosticsSettings.KeepDiagnosticLog,
                                               DiagnosticsSettings.TraceLevel)
            ' The boundary raises the emission gate itself when it opens a
            ' sink, so every path that starts a log - boot, a capture, a
            ' settings change, a restart - gets it without having to remember.
            ReportTraceTransition(TraceCoordinator.Begin(BootTraceFileName, bootLevel, asDetailedCapture:=False))
            Tracing.TraceLine("Boot Tracing on instance:" & ProgramInstance & " " & myAssembly.Location & " " & myVersion.ToString() & " " & Date.Now & " level=" & bootLevel.ToString)
            TraceConfigLocation()
            ' Whether this machine has a debug monitor registered, and whether
            ' this process can be hurt by one. #434 was a launch that took ten
            ' seconds PER TRACE LINE, diagnosed only by reconstructing tick
            ' deltas afterwards, and the cause was environmental and gone by the
            ' time anyone looked. One line here means the next stall trace
            ' answers the question by itself. The probe only ever OPENS the
            ' event - creating it is what induces the fault, machine-wide.
            Tracing.TraceLine(JJTrace.DebugMonitorProbe.Describe(), TraceLevel.Warning)
            ' The boot header above identifies the build; this states the log's
            ' state in the machine-readable form every later session also gets.
            ' Post-boot sessions (captures, resumes) have ONLY the CaptureState
            ' line — the boot header is written exactly once per launch, which
            ' is how capture files ended up anonymous until 2026-08-21.
            TraceCaptureStateMarker()
        End If

        Tracing.TraceLine("GetConfigInfo:" & BaseConfigDir, TraceLevel.Info)

        ' #316: an interface appearing or disappearing under a live session is a
        ' state this app does not survive — bringing a VPN up crashes it. It has
        ' never been root-caused for one recorded reason: tracing was off when it
        ' happened. And even with tracing on, nothing in the tree had ever
        ' subscribed to network change notifications, so a reader would have had
        ' to infer "a VPN came up" from the shape of the wreckage.
        '
        ' Started here rather than inside the BootTrace block because it must be
        ' subscribed whether or not a log is running now — a detailed capture
        ' started later then has the event too. Started BEFORE any connect,
        ' because the whole point is the change nobody was expecting.
        Radios.NetworkChangeWatch.Start()

        ' Which speech backend is driving the user's ears, and whether braille
        ' is reachable. ScreenReaderOutput picks
        ' this in ApplicationEvents, which runs BEFORE tracing exists, so
        ' without this line the fact appears in no trace file anyone could send
        ' us. It is the first thing to check on any "it stopped speaking"
        ' report, and on 2026-08-17 it was the one thing the trace could not
        ' answer.
        Radios.ScreenReaderOutput.TraceBackend()

        ' Per-radio serial-keyed store root. This MUST happen here, at true
        ' startup, not in any radio-window wiring: the store is read and
        ' written at CONNECT time (profile resolution in sendRemoteConnect,
        ' known-radio recording in Connect), which runs long before any
        ' window wires up. Found live 2026-08-06: the assignment sat in
        ' FreqOutHandlersWireCallback, so every connect-time load returned
        ' defaults and every save silently declined - the per-radio feature
        ' was inert exactly where it mattered.
        Radios.RadioConfig.BaseDirectory = BaseConfigDir

        ' Where radioConnectionCacheV1.xml lives - the same folder FlexBase gets
        ' as OpenParms.ConfigDirectory. Set here for the same reason as the line
        ' above: the radio selector reads the roster before any radio window
        ' exists, so it cannot wait for radio wiring to hand it a path.
        Radios.KnownRadioRoster.CacheDirectory = BaseConfigDir & "\Radios"

        ' Audio device selection file name.
        AudioDevicesFile = BaseConfigDir & "\" & audioDevicesBasename

        ' Load keyboard command config data.
        ' Set key config file path before constructing Commands.
        KeyConfigType_V1.PathName = BaseConfigDir & "\" & "KeyDefs.xml"

        ' Create the context for C# KeyCommands.
        Dim keyContext = New JJFlexWpf.KeyCommandContext With {
            .GetRigControl = Function() RigControl,
            .GetPower = Function() Power,
            .GetActiveUIMode = Function() CInt(WpfMainWindow.ActiveUIMode),
            .GetMainWindow = Function() WpfMainWindow,
            .Trace = Sub(msg) Tracing.TraceLine(msg, TraceLevel.Info),
            .GetScanRunning = Function() ScanInProcess,
            .StopScan = Sub() If scan IsNot Nothing Then scan.StopScan(),
            .BeginScan = Sub()
                If (RigControl IsNot Nothing) AndAlso Power AndAlso
                   (Not RigControl.Transmit) AndAlso (scanstate <> scans.memory) Then
                    If scanstate = scans.linear Then
                        If scan IsNot Nothing Then scan.StopScan()
                    Else
                        ' Start asks whether this is still the connection (#1364, repair round 3).
                        NoteScanDialogOpening()
                        scan.ShowDialog()
                        SayOwedScanStartRefusal()
                    End If
                End If
            End Sub,
            .ResumeScan = Sub()
                ' A scan is paused when one is set up but its timer is stopped.
                ' Only PauseScan (scan.vb) leaves it that way, and nothing calls
                ' PauseScan today, so this key can never find a paused scan
                ' (#829). Until pausing is built (#828) it says so, rather than
                ' doing nothing in silence; a genuinely paused scan still
                ' resumes exactly as before.
                Dim scanIsPaused As Boolean = (scanstate <> scans.none) AndAlso (Not ScanInProcess)
                If Not scanIsPaused Then
                    Tracing.TraceLine("ResumeScan: no paused scan to resume", TraceLevel.Info)
                    Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.scan.resume_none_paused"),
                        Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                        subject:=Radios.Speech.SpeechSubject.UnbuiltKey)
                ElseIf (RigControl IsNot Nothing) AndAlso (Not RigControl.Transmit) Then
                    scan.resumeScan()
                End If
            End Sub,
            .UseSavedScan = Sub(name)
                If (RigControl IsNot Nothing) AndAlso Power Then
                    ' The connection is the one in hand when the picker opens
                    ' (#1364, repair round 4), not when it returns.
                    NoteScanDialogOpening()
                    If SelectScan.ShowDialog() = DialogResult.OK Then
                        Dim sd = SavedScans.Item(SelectScan.ItemIndex)
                        Select Case sd.Type
                            Case SavedScanData.ScanTypes.linear
                                scan.doPreset(sd, True)
                                SayOwedScanStartRefusal()
                        End Select
                    End If
                End If
            End Sub,
            .MemoryScan = Sub()
                Try
                    If (RigControl IsNot Nothing) AndAlso (Not RigControl.Transmit) AndAlso (scanstate <> scans.linear) Then
                        If (scanstate = scans.memory) Then
                            If scan IsNot Nothing Then scan.StopScan()
                        Else
                            If MemoryGroupControl Is Nothing Then MemoryGroupControl = New MemoryGroup
                            ' The scan belongs to this connection (#1364, repair
                            ' round 1). Set before the dialog, whose Start button
                            ' starts the timer before the dialog returns.
                            scanStartRefusalOwed = Nothing
                            scanLink = ScanLinkNow()
                            scanRadio = RigControl
                            MemoryScan.ShowDialog()
                            If scanstate = scans.none Then scanRadio = Nothing
                            SayOwedScanStartRefusal()
                        End If
                    End If
                Catch ex As Exception
                    Tracing.TraceLine("memScan:" & ex.Message, TraceLevel.Error)
                End Try
            End Sub,
            .BringUpLogForm = Sub(adifTag)
                If WpfMainWindow.ActiveUIMode = JJFlexWpf.MainWindow.UIMode.Logging AndAlso WpfMainWindow.LoggingLogPanel IsNot Nothing Then
                    Dim fieldName As String = Nothing
                    Select Case adifTag
                        Case "CALL" : fieldName = "CALL"
                        Case "RST_SENT" : fieldName = "RSTSENT"
                        Case "RST_RCVD" : fieldName = "RSTRCVD"
                        Case "NAME" : fieldName = "NAME"
                        Case "QTH" : fieldName = "QTH"
                        Case "STATE" : fieldName = "STATE"
                        Case "GRIDSQUARE" : fieldName = "GRID"
                        Case "COMMENT" : fieldName = "COMMENTS"
                        Case "MODE" : fieldName = "MODE"
                        Case "RIG" : fieldName = "RIG"
                        Case "ANTENNA" : fieldName = "ANTENNA"
                    End Select
                    If fieldName IsNot Nothing Then
                        WpfMainWindow.LoggingLogPanel.FocusField(fieldName)
                    ElseIf adifTag = JJFlexWpf.KeyCommands.IADIF_LogNewEntry Then
                        WpfMainWindow.LoggingLogPanel.NewEntry()
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("logging.log_entry.new_entry"), VerbosityLevel.Terse, True)
                    End If
                    Return
                End If
                ' #814: the operator cancelled the no-log-file choice. Say why
                ' here, before the main window hides for the log form, or the
                ' sentence is lost in the window change; and do not put the
                ' choice up again on a field jump.
                If ContactLog IsNot Nothing AndAlso ContactLog.LogFileDeclined Then
                    Tracing.TraceLine("BringUpLogForm: no log file, choice cancelled earlier; not asking on a field jump", TraceLevel.Info)
                    Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("logging.full_form.no_log_file"),
                        Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                        subject:=Radios.Speech.SpeechSubject.NoLogFile)
                    Return
                End If
                LogEntry.FieldID = adifTag
                Dim saveVisible = WpfMainWindow.Visible
                WpfMainWindow.Visible = False
                LogEntry.ShowDialog()
                WpfMainWindow.Visible = saveVisible
            End Sub,
            .FinalizeLog = Sub()
                If WpfMainWindow.ActiveUIMode = JJFlexWpf.MainWindow.UIMode.Logging AndAlso WpfMainWindow.LoggingLogPanel IsNot Nothing Then
                    WpfMainWindow.LoggingLogPanel.WriteEntry()
                    Return
                End If
                LogEntry.Write()
            End Sub,
            .SetLogDateTime = Sub() LogEntry.SetLogDateTime(),
            .GetLogFileName = Sub() ShowLogCharacteristicsDialog(),
            .SearchLog = Sub()
                Dim thrd As New Threading.Thread(Sub() FindLogEntry.ShowDialog())
                thrd.SetApartmentState(Threading.ApartmentState.STA)
                thrd.Start()
            End Sub,
            .LogStats = Sub()
                Dim obj As New LogStats()
                obj.ShowLogStats()
            End Sub,
            .GetCWText = Function()
                If CWText Is Nothing OrElse CWText.Length = 0 Then Return Array.Empty(Of CWMessageItem)()
                Dim items(CWText.Length - 1) As CWMessageItem
                For i = 0 To CWText.Length - 1
                    items(i) = New CWMessageItem(CWText(i).key, CWText(i).message, CWText(i).Label, CWText(i).Audio)
                Next
                Return items
            End Function,
            .SendCW = Function(msg)
                ' The rig's answer is returned, so a refused or unsent message
                ' is never shown as sent or said as "Sending" (#1364).
                If (RigControl IsNot Nothing) AndAlso Power Then Return RigControl.SendCW(msg)
                Tracing.TraceLine("SendCW: not sent, " & If(RigControl Is Nothing, "no radio", "the radio session is not powered"), TraceLevel.Info)
                Return False
            End Function,
            .WriteTextX = Sub(windowId, text, disposition, clear) WriteTextX(CType(windowId, WindowIDs), text, disposition, clear),
            .DisplayFreq = Sub() WpfMainWindow.FreqOut.FocusFrequencyField(),
            .WriteFreq = Sub()
                If FreqInput.ShowDialog() = DialogResult.OK Then
                    Dim input = FreqInput.Buffer.Trim()
                    Tracing.TraceLine($"WriteFreq: FreqInput.Buffer='{input}'", TraceLevel.Info)
                    If input.Equals("cqtest", StringComparison.OrdinalIgnoreCase) Then
                        WpfMainWindow.ShowEarconScratchpad()
                        Return
                    End If
                    ' Check for calibration reference
                    Tracing.TraceLine($"WriteFreq: checking calibration for '{input}'", TraceLevel.Info)
                    Dim calibRef = JJFlexWpf.CalibrationEngine.VerifyCalibration(input)
                    Tracing.TraceLine($"WriteFreq: calibRef={If(calibRef, "null")}", TraceLevel.Info)
                    If calibRef IsNot Nothing Then
                        WpfMainWindow.HandleCalibrationFromFreqInput(calibRef)
                        Return
                    End If
                    If RigControl IsNot Nothing Then
                        Dim newHz As Long = WriteFreq(input)
                        ' Check band boundary against the value we just wrote.
                        ' RigControl.VirtualRXFrequency lags behind a FlexLib
                        ' round-trip so reading it back here saw the OLD freq
                        ' and the boundary speech was deferred to the next
                        ' tune step (BUG-054).
                        Dim handlers = WpfMainWindow.FreqHandlers
                        If handlers IsNot Nothing Then
                            handlers.CheckBandBoundary(CULng(newHz))
                        End If
                    Else
                        ' SetFreq opts in to RunsWithoutRadio so the dialog
                        ' opens with no radio (easter egg + calibration paths).
                        ' If the user actually typed a frequency to tune, the
                        ' apply-time speech tells them why nothing happened —
                        ' silent failure violates the no-silent-keystrokes rule.
                        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tune.no_radio"), Radios.VerbosityLevel.Critical, True)
                    End If
                End If
            End Sub,
            .GotoReceive = Sub() WpfMainWindow.ReceivedTextBox.Focus(),
            .GotoSend = Sub()
                DirectCW = False
                WpfMainWindow.SentTextBox.Focus()
            End Sub,
            .GotoSendDirect = Sub()
                DirectCW = True
                WpfMainWindow.SentTextBox.Focus()
            End Sub,
            .StartPanning = Sub()
                If CurrentOp.BrailleDisplaySize = 0 Then
                    MsgBox(RequiresBrailleDisplay)
                    Return
                End If
                If (RigControl IsNot Nothing) AndAlso RigControl.myCaps.HasCap(Radios.RigCaps.Caps.Pan) Then
                    If OpenParms IsNot Nothing AndAlso OpenParms.PanField IsNot Nothing Then
                        OpenParms.PanField.Focus()
                    End If
                End If
            End Sub,
            .CycleContinuous = Sub() MsgBox(Radios.Lexicon.Get("connect.session.feature_no_longer_supported")),
            .DisplayMemory = Sub()
                If RigControl Is Nothing Then
                    ' ShowMemory opts in to RunsWithoutRadio. Memories live
                    ' radio-side, so we can't open the dialog with meaningful
                    ' data when disconnected — but going silent would violate
                    ' the no-silent-keystrokes rule. Speak the action-aware
                    ' no-radio message in place of the dispatcher's generic
                    ' announcement.
                    Radios.ScreenReaderOutput.SpeakNoRadioConnected("show memories")
                    Return
                End If
                Try
                    RigControl.ShowMemoriesDialog?.Invoke()
                Catch ex As Exception
                    Tracing.TraceLine("memory display:" & ex.Message, TraceLevel.Error)
                End Try
            End Sub,
            .ShowMenus = Sub() MsgBox(Radios.Lexicon.Get("connect.session.menus_not_available")),
            .ShowReverseBeacon = Sub() ReverseBeacon.ShowDialog(),
            .ShowDXCluster = Sub() ShowArCluster(),
            .StationLookup = Sub()
                If LookupStation IsNot Nothing Then LookupStation.Finished()
                LookupStation = CreateStationLookupWindow()
                LookupStation.ShowDialog()
                ' #310: this called HandleLogContactResult, which traced "stub -
                ' wiring in Phase 9.5" and returned. So Station Lookup's Log
                ' Contact button set WantsLogContact, filled LookupData, and
                ' nothing on earth read either of them - the button did nothing
                ' at all, silently.
                If LookupStation.WantsLogContact AndAlso LookupStation.LookupData IsNot Nothing Then
                    Dim d = LookupStation.LookupData
                    WpfMainWindow.PreFillLogEntryFromLookup(
                        d.CallSign, d.Name, d.QTH, d.State, d.Grid)
                End If
            End Sub,
            .GatherDebug = Sub() DebugInfo.GetDebugInfo(),
            .ShowATUMemories = Sub()
                Try
                    If RigControl IsNot Nothing AndAlso RigControl.myCaps.HasCap(RigCaps.Caps.ATMems) Then
                        RigControl.AntennaTunerMemories()
                    Else
                        MsgBox(Radios.Lexicon.Get("connect.session.not_supported_for_radio"))
                    End If
                Catch
                End Try
            End Sub,
            .RebootRadio = Sub()
                ' Shared with the Settings → Radio Setup → Restart button. The
                ' helper owns the no-radio announcement, the confirmation dialog
                ' that names the other stations about to be dropped, and the
                ' deliberate absence of a presence gate — see RadioMaintenance for
                ' why reboot is ungated.
                JJFlexWpf.RadioMaintenance.RebootWithConfirmation(
                    RigControl, AddressOf WpfMainWindow.powerNowOff)
            End Sub,
            .ShowTXControls = Sub()
                ' Sprint 33 Track J (#109). Both exits from here used to be
                ' silent: no radio returned without a word, and the
                ' ?.Invoke() below was a guaranteed no-op because nothing
                ' ever assigned ShowTXControlsDialog. The command is
                ' reachable from Command Finder, so an operator could run it
                ' and get nothing at all — no window, no speech, no way to
                ' tell a bug from a feature that was never built. That
                ' violates the no-silent-keystrokes rule twice over.
                If RigControl Is Nothing Then
                    Radios.ScreenReaderOutput.SpeakNoRadioConnected("show transmit controls")
                    Return
                End If
                If RigControl.ShowTXControlsDialog Is Nothing Then
                    ' Assigned in MainWindow.OnRadioStarted. Reaching here
                    ' means the command ran before post-start wiring.
                    Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tx.controls_not_ready"),
                                                    Radios.VerbosityLevel.Critical, True)
                    Return
                End If
                Try
                    RigControl.ShowTXControlsDialog.Invoke()
                Catch ex As Exception
                    Tracing.TraceLine("TX controls display:" & ex.Message, TraceLevel.Error)
                End Try
                WpfMainWindow.FreqOut.FocusDisplay()
            End Sub,
            .AudioSetup = Sub() GetNewAudioDevices(),
            .ShowLogCharacteristics = Sub()
                ' #310: pointed at a MainWindow method whose entire body was a
                ' trace line saying "wiring in Phase 9.5". Ctrl+Shift+N
                ' dispatched, reached the handler, and nothing happened - no
                ' announcement, no failure, no disabled state. This is the same
                ' dialog the Logging menu has always opened.
                ShowLogCharacteristicsDialog()
            End Sub,
            .LogOpenFullForm = Sub()
                ' #310, same shape as ShowLogCharacteristics above. Ctrl+Alt+L
                ' now reaches the full log form that Alt+C already opened.
                OpenFullLogEntryForm()
            End Sub,
            .PCAudioToggle = Sub()
                If RigControl IsNot Nothing Then
                    Dim wanted As Boolean = Not RigControl.PCAudio
                    RigControl.PCAudio = wanted
                    ' Threads Track (2026-08-12): remember the operator's
                    ' choice per radio (intent, not outcome) so the
                    ' remember-last on-connect mode can restore it.
                    Radios.RadioConfig.RecordPcAudioUserChoice(RigControl.SelectedRadioSerial, wanted)
                    ' Sprint 32 Track E, #128. PC audio is reachable three ways
                    ' -- this hotkey, the Audio menu, and the Settings checkbox
                    ' -- and every one of them was silent, which is what
                    ' surfaced the whole toggle sweep. Read the radio back
                    ' rather than trusting the request: turning PC audio on
                    ' fails when there is no usable sound device, and a rising
                    ' tone over a toggle that did not happen is a confident lie.
                    ' The other two roads already read back for their speech;
                    ' this one did not read back at all.
                    JJFlexWpf.EarconPlayer.ToggleTone(RigControl.PCAudio)
                End If
            End Sub,
            .AudioMenuString = Function()
                If (RigControl IsNot Nothing) AndAlso RigControl.PCAudio Then
                    Return "Turn off PC audio"
                Else
                    Return "Turn on PC audio"
                End If
            End Function,
            .SMeterMenuString = Function()
                If (RigControl IsNot Nothing) AndAlso RigControl.SmeterInDBM Then
                    Return "SMeter in S-units"
                Else
                    Return "SMeter in dBm"
                End If
            End Function,
            .LogPaneSwitch = Sub() WpfMainWindow.ToggleLoggingPaneFocusForHotkey(),
            .GetConfigDirectory = Function() BaseConfigDir,
            .FormatKey = Function(k) KeyString(k),
            .Toggle1 = Sub()
                If (OpenParms IsNot Nothing) AndAlso (OpenParms.NextValue1 IsNot Nothing) AndAlso Power Then
                    OpenParms.NextValue1()
                End If
            End Sub,
            .ClusterShutdown = Sub()
                If (ClusterScreens Is Nothing) OrElse (ClusterScreens.Count = 0) Then Return
                Tracing.TraceLine("ClusterShutdown", TraceLevel.Info)
                For i = 0 To ClusterScreens.Count - 1
                    Dim cluster = ClusterScreens(i)
                    Try
                        If cluster IsNot Nothing Then
                            cluster.LoginCancel()
                            cluster.Close()
                            cluster.Dispose()
                        End If
                    Catch ex As Exception
                        Tracing.TraceLine("ClusterShutdown:" & ex.Message, TraceLevel.Error)
                    End Try
                Next
                ClusterScreens.Clear()
            End Sub,
            .DisplayDecodedText = Sub(text)
                Dim disposition As Integer = 0
                If CurrentOp.ConstrainedDecode Then disposition = -CurrentOp.CWDecodeCells
                WriteTextX(WindowIDs.ReceiveDataOut, text, disposition, False)
            End Sub
        }
        Commands = New JJFlexWpf.KeyCommands(keyContext)

        ' Wire SaveDefaultSmartLinkAccount early so menu → Manage SmartLink works
        WpfMainWindow.SaveDefaultSmartLinkAccount = Sub(email)
                                                         Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                                         Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                                         cfg.SmartLinkAccountEmail = email
                                                         cfg.Save(BaseConfigDir, opName)
                                                         Tracing.TraceLine($"SaveDefaultSmartLinkAccount: saved {email}", TraceLevel.Info)
                                                     End Sub
        WpfMainWindow.GetDefaultSmartLinkEmail = Function() As String
                                                     Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                                     Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                                     Return If(cfg.SmartLinkAccountEmail, "")
                                                 End Function
        WpfMainWindow.SetSessionSmartLinkAccount = Sub(email)
                                                       SessionSmartLinkEmail = If(email, "")
                                                       Tracing.TraceLine($"SetSessionSmartLinkAccount: session override = '{SessionSmartLinkEmail}'", TraceLevel.Info)
                                                   End Sub

        ' One resolver for "which SmartLink account is in play". FlexBase's
        ' account loading (registration preflight and the background
        ' registration query on local connects) asks this hook instead of
        ' guessing most-recently-used — the 2026-08-10 bug where every launch
        ' silently opened a SmartLink session on another operator's account.
        ' The hook is Shared on FlexBase, so this single wiring covers every
        ' instance: wpfSelectorProc's and auto-connect's alike (GetConfigInfo
        ' runs in InitializeApplication, before either path can construct one).
        Radios.FlexBase.ResolveCurrentAccountHook = Function() ResolveSmartLinkAccount()

        ' Load operator and rig data.
        Operators = New PersonalData(BaseConfigDir)
        ' The microphone hold reads the operator's callsign at each notice, on
        ' the thread that changed the list, never on the audio thread (#1407).
        ' Handed in HERE, once the list exists: handing it in takes the first
        ' reading, and every later notice the list raises takes another.
        Radios.FlexBase.MicHoldCallsignSource = AddressOf currentOperatorCallsign
        ' There must be a default operator!
        ' #1306: remembered so the no-callsign reminder is not shown on the
        ' launch that has just been through the operator form, which asks.
        ' Two routes: on a first run PersonalData's own load opens the form and
        ' the new operator is already the default, so the loop below never
        ' runs; otherwise the loop asks for a default operator.
        Dim operatorCreatedThisLaunch As Boolean = Operators.CreatedOperatorOnLoad
        While CurrentOp Is Nothing
            SetCurrentOp(Operators.TheDefault, Operators.DefaultID)
            If CurrentOp Is Nothing Then
                operatorCreatedThisLaunch = True
                If MessageBox.Show(AppShellForm, reqOpMsg, reqOpMsgTitle, MessageBoxButtons.YesNo) <> DialogResult.Yes Then
                    End
                End If
                Lister.TheList = Operators
                Lister.ShowDialog()
            End If
        End While
        ' #1306: the startup reminder reads the operator's callsign the same
        ' way the radio's callsign check does, at the moment it asks.
        If WpfMainWindow IsNot Nothing Then
            WpfMainWindow.OperatorCreatedThisLaunch = operatorCreatedThisLaunch
            WpfMainWindow.OperatorCallsignSource = AddressOf currentOperatorCallsign
        End If

        ' setup log file
        ConfigContactLog()

        ' Now that the operator is known, rebuild the operations menu (for trace toggle).
        ' Sprint 10: Route to WPF MainWindow instead of Form1.
        If WpfMainWindow IsNot Nothing Then WpfMainWindow.SetupOperationsMenu()

        ' Check for W2 watt meter.
        W2ConfigFile = BaseConfigDir & "\" & W2ConfigFileBasename
        ConfigW2(True) ' only setup if already configured.
    End Sub

    Friend Sub SetCurrentOp(ByVal op As PersonalData.personal_v1,
                            ByVal id As Integer)
        If op IsNot Nothing Then
            Tracing.TraceLine("SetCurrentOp(" & op.fullName & "," & id.ToString & ")", TraceLevel.Info)
        Else
            Tracing.TraceLine("SetCurrentOp:no operator", TraceLevel.Error)
            id = -1
        End If
        CurrentOpID = id
        If id = -1 Then
            Return
        End If

        ' Update the key dictionaries.
        Commands.UpdateCWText()
        ' Setup macros
        MacroItems.Items(MacroItems.MacroIDS.myCallSign).Acquire =
            Function()
                Return op.callSign
            End Function
        MacroItems.Items(MacroItems.MacroIDS.myName).Acquire =
            Function()
                Return op.handl
            End Function
        MacroItems.Items(MacroItems.MacroIDS.myQTH).Acquire =
            Function()
                Return op.qth
            End Function

        ' Get the default profile for legacy users.
        If CurrentOp.Profiles Is Nothing Then
            CurrentOp.Profiles = New List(Of Profile_t)
        End If
        If (CurrentOp.Profiles.Count = 0) Then
            ' no profile defined with the user's data.
            ' Old default was a global and tx profile.
            CurrentOp.Profiles.Add(New Profile_t(Profile_t.GenerateProfileName(CurrentOp.callSign), ProfileTypes.global, True))
            CurrentOp.Profiles.Add(New Profile_t("Default", ProfileTypes.tx, True))
        End If
    End Sub

    Friend Sub ConfigContactLog()
#If 0 Then
        Logs.NewLog(CurrentOp.HamqthID, CurrentOp.HamqthPassword)
#End If
        Logs.NewLog(HamqthLookupID, HamqthLookupPassword)
        ContactLog = New LogClass(CurrentOp.LogFile)
        logSetup()
        ' Setup macros
        MacroItems.Items(MacroItems.MacroIDS.callSign).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_Call)
            End Function
        MacroItems.Items(MacroItems.MacroIDS.name).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_Name)
            End Function
        MacroItems.Items(MacroItems.MacroIDS.QTH).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_QTH)
            End Function
        MacroItems.Items(MacroItems.MacroIDS.myRST).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_MyRST)
            End Function
        MacroItems.Items(MacroItems.MacroIDS.RST).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_HisRST)
            End Function
        MacroItems.Items(MacroItems.MacroIDS.mySerial).Acquire =
            Function()
                Return LogEntry.getFieldTextValue(AdifTags.ADIF_SentSerial)
            End Function
    End Sub

    ''' <summary>
    ''' start dup checking
    ''' </summary>
    Private Sub logSetup()
        ' Can't do this if there's no log.
        ' Sprint 10: Route to WPF StatusBar via StatusBox adapter.
        StatusBox?.Write("LogFile", " ")
        If (ContactLog.Name = vbNullString) Or (Not File.Exists(ContactLog.Name)) Then
            Return
        End If
        Dim session = New LogSession(ContactLog)
        If Not session.Start() Then
            Tracing.TraceLine("startDupChecking couldn't start session", TraceLevel.Error)
            Return
        End If
        StatusBox?.Write("LogFile", LogCharacteristics.TrimmedFilename(ContactLog.Name, 20))
        ' Set the keys from the log form.
        Dim defs = New Collection(Of KeyDefType)
        For Each fld As LogField In session.FormData.Fields.Values
            If fld.KeyName <> vbNullString Then
                ' First use the name to get the id.
                fld.KeyID = JJFlexWpf.KeyCommands.GetKeyFromTypename(fld.KeyName)
                ' Get the entry to set in my keyTable.
                Dim t As KeyTableEntry = Commands.Lookup(CType(fld.KeyID, CommandValues))
                If (t IsNot Nothing) Then
                    defs.Add(t.KeyDef)
                End If
            End If
        Next
        ' Add any keys for use when logging.
        For Each ktbl As KeyTableEntry In Commands.KeyTable
            If ktbl.UseWhenLogging Then
                defs.Add(ktbl.KeyDef)
            End If
        Next
        Commands.SetValues(defs.ToArray, KeyTypes.Log, False)

        ' Setup dup checking and other log calculations and fixup.
        Dim dupCheck As LogDupChecking.DupTypes
        dupCheck = CType(CInt(session.GetHeaderFieldText(AdifTags.HDR_DupCheck)), LogDupChecking.DupTypes)
        Dups = Nothing
        Tracing.TraceLine("startDupChecking:" & dupCheck.ToString, TraceLevel.Info)
        If dupCheck <> LogDupChecking.DupTypes.none Then
            Dups = New LogDupChecking(dupCheck)
        End If

        Dim countriesdb As CountriesDB = Nothing
        ' For each log record...
        While (Not session.EOF) AndAlso session.NextRecord()
            Dim needUpdate As Boolean = False ' set if need to update the record.
            If session.NeedFrequencyFix Then
                ' Fix bogus frequencies.
                Dim item As LogFieldElement
                item = session.getField(AdifTags.ADIF_RXFreq, False, session.FieldDictionary)
                If (item IsNot Nothing) AndAlso (item.Data <> vbNullString) Then
                    item.Data = fixFreq(item.Data)
                End If
                item = session.getField(AdifTags.ADIF_TXFreq, False, session.FieldDictionary)
                If (item IsNot Nothing) AndAlso (item.Data <> vbNullString) Then
                    item.Data = fixFreq(item.Data)
                End If
                needUpdate = True
            End If

            ' maintain dup checking
            If dupCheck <> LogDupChecking.DupTypes.none Then
                Dim key As New LogDupChecking.keyElement(session, DupType)
                Dups.AddToDictionary(key)
            End If

            ' See if need to update the DXCC info.
            If session.FormData.NeedCountryInfo Then
                Dim callItem As LogFieldElement = session.getField(AdifTags.ADIF_Call, False, session.FieldDictionary)
                If (callItem IsNot Nothing) AndAlso (callItem.Data <> vbNullString) Then
                    Dim dxccItem As LogFieldElement = session.getField(AdifTags.ADIF_DXCC, False, session.FieldDictionary)
                    If (dxccItem IsNot Nothing) AndAlso (dxccItem.Data = vbNullString) Then
                        ' no DXCC info.
                        If countriesdb Is Nothing Then
                            countriesdb = New CountriesDB
                        End If
                        Dim rec As Record = countriesdb.LookupByCall(callItem.Data)
                        If rec IsNot Nothing Then
                            dxccItem.Data = rec.CountryID
                            needUpdate = True
                        End If
                    End If
                End If
            End If

            ' Perform any housekeeping such as score calculation.
            If session.FormData.WriteEntry IsNot Nothing Then
                session.FormData.WriteEntry(session.FieldDictionary, Nothing)
            End If

            If needUpdate Then
                session.Update()
            End If
        End While

        session.EndSession()
    End Sub

    ''' <summary>
    ''' Get the station name.
    ''' </summary>
    Friend Function getStationName() As String
        Dim rv As String = CurrentOp.callSign
        If rv = vbNullString Then
            rv = Dns.GetHostName()
        End If
        If rv = vbNullString Then
            rv = "unknown"
        End If
        Return rv
    End Function

    ' FlexControl knob stuff
    Private knobThread As Thread = Nothing
    Friend Sub SetupKnob()
        knobThread = New Thread(AddressOf knobThreadProc)
        knobThread.Name = "knob thread"
        knobThread.Start()
    End Sub

    Friend Sub StopKnob()
        If knobThread IsNot Nothing Then
            knobThread.Interrupt()
            Try
                If knobThread.IsAlive Then
                    knobThread.Join()
                End If
            Catch ex As Exception
                ' ignore
            End Try
        End If
    End Sub

    ''' <summary>
    ''' The FlexControl knob's own thread: build the knob, then park until
    ''' StopKnob interrupts.
    '''
    ''' #319, the residual of BUG-004. The shutdown half was genuinely fixed —
    ''' FlexKnob.Dispose has the catch-all that covers the unguarded
    ''' Serial.Close(). The CONSTRUCTION half never was: the only catch here
    ''' was ThreadInterruptedException, so anything else thrown by
    ''' New FlexKnob was unhandled on a thread with nothing above it, and an
    ''' unhandled exception on any thread ends the process. No dialog, no
    ''' speech, nothing said — at startup, before the operator has anything to
    ''' work with.
    '''
    ''' It is not theoretical. The original BUG-004 fault was a
    ''' FileNotFoundException out of a serial-port assembly, which is exactly
    ''' this shape, and this thread starts whether or not a knob is plugged in
    ''' — which is most installs.
    '''
    ''' So: catch broadly, say what happened in the log, and leave Knob as
    ''' Nothing, which is the state every operator without a knob already runs
    ''' in. Nothing is spoken, deliberately: we cannot tell from here whether
    ''' the operator owns a knob, and an announcement most people cannot act on
    ''' is noise — and noise is how a warning that matters gets ignored.
    ''' </summary>
    Private Sub knobThreadProc()
        Try
            ' setup the knob and let it run
            Knob = New FlexKnob
            Thread.Sleep(Timeout.Infinite)
        Catch ex As ThreadInterruptedException
            ' done with the knob
            If Knob IsNot Nothing Then
                Knob.Dispose()
                Knob = Nothing
            End If
        Catch ex As Exception
            ' #319: containment, and a trace that survives. Everything in here
            ' is itself guarded — a failure while REPORTING a failure would put
            ' the process back exactly where this catch was added to rescue it
            ' from.
            Try
                Tracing.TraceLine(
                    "knobThreadProc: the FlexControl knob could not be set up, so this " &
                    "session runs without one — the same as every install with no knob " &
                    "attached. " & ex.ToString(), TraceLevel.Error)
            Catch
            End Try
            Try
                If Knob IsNot Nothing Then Knob.Dispose()
            Catch
            End Try
            Knob = Nothing
        End Try
    End Sub

    ' Remove consequtive periods
    Private Function fixFreq(inFreq As String) As String
        Dim rv As String = vbNullString
        Dim wasPeriod As Boolean = False
        For i As Integer = 0 To inFreq.Length - 1
            If inFreq(i) = "." Then
                If wasPeriod Then
                    Continue For
                Else
                    wasPeriod = True
                End If
            Else
                wasPeriod = False
            End If
            rv &= inFreq(i)
        Next
        Return rv
    End Function

    Friend Sub ConfigW2(suppressDialog As Boolean)
        Tracing.TraceLine("ConfigW2:" & suppressDialog, TraceLevel.Info)
        If W2WattMeter IsNot Nothing Then
            W2WattMeter.Dispose()
        End If
        W2WattMeter = New W2(W2ConfigFile)
        If suppressDialog Then
            ' Called from GetConfigInfo().
            ' Only setup if already configured.
            If W2WattMeter.IsConfigured Then
                W2WattMeter.Setup() ' no config dialogue
            End If
        Else
            ' User wants to configure.
            W2WattMeter.Setup(True)
        End If
    End Sub
    ''' <summary>
    ''' Configure W2 wattmeter.
    ''' </summary>
    Friend Sub ConfigW2()
        ConfigW2(False)
    End Sub

    ''' <summary>
    ''' Validatte a path or file name
    ''' </summary>
    ''' <param name="name"></param>
    ''' <returns>true if good</returns>
    Friend Function IsValidFileNameOrPath(ByVal name As String) As Boolean
        ' Determines if the name is empty or all white space.
        If (name = vbNullString) OrElse (name.Trim = vbNullString) Then
            Return False
        End If

        ' Determines if there are bad characters in the name. 
        For Each badChar As Char In System.IO.Path.GetInvalidPathChars
            If InStr(name, badChar) > 0 Then
                Return False
            End If
        Next

        ' The name passes basic validation. 
        Return True
    End Function
#End Region

    ' region - Scan stuff
#Region "scan"
    Friend SavedScans As SavedScanData
    Friend Enum scans
        none
        linear
        memory
    End Enum
    Friend scanstate As scans = scans.none
    ''' <summary>
    ''' The connection a running scan was started on (#1364, repair round 1).
    ''' A scan's timer is the main window's and outlives any one radio, so each
    ''' tick asks scan.ScanMayTouch whether the radio in hand is still this one,
    ''' and a stale tick stops the scan instead of writing to no radio, or to a
    ''' radio connected since. Set when a scan starts; cleared by scan.StopScan.
    ''' </summary>
    Friend scanRadio As FlexBase = Nothing
    ''' <summary>
    ''' The connection a running or paused scan was started on (#1364, repair
    ''' round 2): the radio object outlives an unexpected drop and can be
    ''' reconnected, so the scan is bound to the connection, not only the radio.
    ''' </summary>
    Friend scanLink As Object = Nothing

    ''' <summary>The connection the radio in hand is on now, or Nothing.</summary>
    Friend Function ScanLinkNow() As Object
        Return If(RigControl Is Nothing, Nothing, CType(RigControl.CurrentConnectionBinding, Object))
    End Function

    ''' <summary>
    ''' The radio and connection a linear scan's dialog was opened on (#1364,
    ''' repair round 3). Start asks whether they are still the ones in hand
    ''' before it writes anything; the memory scan's dialog records its owner
    ''' in <see cref="scanRadio"/> and <see cref="scanLink"/> before it opens.
    ''' </summary>
    Friend scanOpenedOn As FlexBase = Nothing
    Friend scanOpenedLink As Object = Nothing

    ''' <summary>
    ''' A linear scan's dialog is about to open on the radio in hand. The saved
    ''' scan door calls it before its picker opens (#1364, repair round 4), so a
    ''' connection that drops and comes back while the picker is open is not
    ''' taken for the one the scan was chosen on.
    ''' </summary>
    Friend Sub NoteScanDialogOpening()
        scanOpenedLink = ScanLinkNow()
        scanOpenedOn = RigControl
        scanStartRefusalOwed = Nothing
    End Sub

    ''' <summary>
    ''' The scan whose Start was refused inside its dialog, owed its sentence
    ''' once that dialog has closed (#1364, repair round 4), or Nothing.
    ''' </summary>
    Friend scanStartRefusalOwed As String = Nothing

    ''' <summary>How long after the dialog has closed and the dispatcher is idle the refusal is said.</summary>
    Friend Const ScanRefusalSettleMs As Integer = 300

    ''' <summary>
    ''' Start, before anything is written (#1364, repair round 3): True when the
    ''' connection <paramref name="startedOn"/> and <paramref name="startedLink"/>
    ''' name is no longer the live one in hand, after saying so (DRAFT). Nothing
    ''' has been written by then: no Running status, no tune, no timer.
    ''' </summary>
    ''' <remarks>Asked FIRST, before the dialog's own field checks (repair round
    ''' 4): a dialog whose radio has gone says that, not that a field is wrong.
    ''' The sentence is said by <see cref="SayOwedScanStartRefusal"/> once the
    ''' dialog has closed and focus has landed, because speech said inside a
    ''' dialog that is closing is flushed by the window change.</remarks>
    Friend Function ScanStartRefused(startedOn As Object, startedLink As Object, which As String) As Boolean
        If scan.ScanMayTouch(startedOn, RigControl, startedLink, ScanLinkNow(),
                             RigControl IsNot Nothing AndAlso RigControl.IsConnected) Then Return False
        Tracing.TraceLine(which & " Start: the radio connection its dialog was opened on is gone; nothing tuned, no scan started;" &
                          " the dialog closes and says why once it has", TraceLevel.Info)
        scanStartRefusalOwed = which
        Return True
    End Function

    ''' <summary>
    ''' After a scan dialog has returned (#1364, repair round 4): when its Start
    ''' was refused because the connection had gone, the refusal (DRAFT) is
    ''' said now, after the window change, once the dispatcher is idle and the
    ''' reader has announced where focus landed. Traced at both steps, so the
    ''' order (closed, then said) can be read in the log.
    ''' </summary>
    Friend Sub SayOwedScanStartRefusal()
        Dim which As String = scanStartRefusalOwed
        scanStartRefusalOwed = Nothing
        If which Is Nothing Then Return
        Tracing.TraceLine(which & " Start refused: its dialog has closed; the refusal waits for focus to land", TraceLevel.Info)
        Dim sayIt As Action = Sub()
                                  Tracing.TraceLine(which & " Start refused: said now, after its dialog closed", TraceLevel.Info)
                                  Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.scan.start_connection_gone"),
                                      Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                                      subject:=Radios.Speech.SpeechSubject.ScanStartRefused)
                              End Sub
        If WpfMainWindow Is Nothing Then
            sayIt()
            Return
        End If
        WpfMainWindow.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            New Action(Async Sub()
                           Await System.Threading.Tasks.Task.Delay(ScanRefusalSettleMs)
                           sayIt()
                       End Sub))
    End Sub

    ''' <summary>Whether a scan may write to the radio in hand now: its own radio, on its own still-live connection.</summary>
    Friend Function ScanMayTouchNow() As Boolean
        Return scan.ScanMayTouch(scanRadio, RigControl, scanLink, ScanLinkNow(),
                                 RigControl IsNot Nothing AndAlso RigControl.IsConnected)
    End Function
    Friend ReadOnly Property ScanInProcess As Boolean
        Get
            Return If(WpfMainWindow IsNot Nothing, WpfMainWindow.ScanTimerEnabled, False)
        End Get
    End Property
    Friend MemoryGroupControl As MemoryGroup
    Friend speechStatus, autoModeStatus As Boolean
    Friend modeStatus As String
    ''' <summary>
    ''' Sprint 10: Scan timer routed to WPF MainWindow.ScanTimer (DispatcherTimer).
    ''' Replaces old Form1.ScanTmr (WinForms Timer) dependency.
    ''' </summary>
    Friend ReadOnly Property scanTimer As System.Windows.Threading.DispatcherTimer
        Get
            Return If(WpfMainWindow IsNot Nothing, WpfMainWindow.ScanTimer, Nothing)
        End Get
    End Property
    ''' <summary>
    ''' Sprint 10: Status writer routed to WPF MainWindow.WriteStatus().
    ''' Replaces old Form1.StatusBox (RadioBoxes.MainBox) dependency.
    ''' </summary>
    Private _statusBoxAdapter As StatusBoxAdapter
    Friend ReadOnly Property StatusBox As StatusBoxAdapter
        Get
            If _statusBoxAdapter Is Nothing AndAlso WpfMainWindow IsNot Nothing Then
                _statusBoxAdapter = New StatusBoxAdapter(WpfMainWindow)
            End If
            Return _statusBoxAdapter
        End Get
    End Property
#End Region

    Friend Const MHZSIZE As Integer = 5
    Friend Const KHZSIZE As Integer = 6
    Friend Const FREQSIZE As Integer = MHZSIZE + KHZSIZE
    Friend Const SMETERSIZE As Integer = 4
    Friend Const RITOFFSETSIZE As Integer = 4 ' 4 digits

    Private Function iFormatFreq(ByVal str As String) As String
        ' Format the frequency for display.
        If str.Length <> FREQSIZE OrElse Not IsNumeric(str) Then
            Return Nothing
        End If
        Dim mhzi As Integer = CInt(str.Substring(0, MHZSIZE))
        ' note that CStr(mhzi) removes leading zeros.
        Dim khz As String = str.Substring(MHZSIZE, KHZSIZE)
        str = khz.Insert(3, ".")
        Return CStr(mhzi) & "." & str
    End Function
    ''' <summary>
    ''' (Overloaded) format the frequency for display
    ''' </summary>
    ''' <param name="IFText">Text from the IF command</param>
    ''' <returns>displayable frequency</returns>
    Friend Function FormatFreq(ByVal IFText As String) As String
        ' Format from "IF" data, or just a frequency.
        Dim freq, rit As String
        Dim vfo As String = ""
        Dim split As String = ""
        Dim i As Integer = 0
        Try
            freq = iFormatFreq(IFText.Substring(i, FREQSIZE))
        Catch ex As Exception
            Tracing.TraceLine("FormatFreq bogus string:" & IFText & " " & ex.Message, TraceLevel.Error)
            Return ""
        End Try
        ' Get RIT offset
        i += 16
        If i >= IFText.Length Then
            Return freq
        End If
        Try
            rit = IFText(i)
            If Not ((rit = " ") OrElse (rit = "+") OrElse (rit = "-")) Then
                ' bogus IF packet
                Return freq
            End If
            If rit = " " Then
                rit = "+"
            End If
            i += 1
            rit &= IFText.Substring(i, RITOFFSETSIZE)
            If ((IFText.Substring(i + RITOFFSETSIZE, 1) = "1") Or _
                (IFText.Substring(i + RITOFFSETSIZE + 1, 1) = "1")) Then
                ' RIT/XIT enabled
                freq &= rit
                If (IFText.Substring(i + RITOFFSETSIZE + 1, 1) = "1") Then
                    ' Xit
                    freq &= "x"
                End If
            End If
            i += RITOFFSETSIZE + 2 + 1
            ' Get the VFO.
            If IFText(i + 4) = "0" Then
                vfo = "A"
            Else
                vfo = "B"
            End If
            If (IFText.Substring(i + 6, 1) = "1") Then
                ' split
                split = "S"
            End If
        Catch ex As Exception
            ' Can happen if just the frequency is passed or the data is bogus.
            ' Return the frequency so far.
            Tracing.TraceLine("FormatFreq exception:" & IFText & " " & ex.Message, TraceLevel.Error)
        End Try
        ' Note that split and vfo are empty if not applicable.
        Return split & vfo & freq
    End Function
    ''' <summary>
    ''' (Overloaded) format the frequency for display
    ''' </summary>
    ''' <param name="freq">64-bit frequency</param>
    ''' <returns>displayable frequency</returns>
    Friend Function FormatFreq(ByVal freq As ULong) As String
        Return FormatFreqUlong(freq)
    End Function

    Private Const threeZeros As String = "000"
    Friend Function FormatFreqUlong(ByVal freq As ULong) As String
        Dim rv As String = ""
        Dim str As String = freq.ToString
        ' Make string at least 7 characters long.
        For i As Integer = 0 To 6 - str.Length
            str = "0" & str
        Next
        Dim len = str.Length
        rv = str.Substring(0, len - 6) & "."c & str.Substring(len - 6, 3) &
                "."c & str.Substring(len - 3)
        Return rv
    End Function

    ''' <summary>
    ''' get numeric frequency string
    ''' </summary>
    ''' <param name="str">string containing frequency as mm.kkk.hhh </param>
    ''' <returns>int64 value</returns>
    Friend Function FreqInt64(ByVal str As String) As ULong
        Dim str2 As String = "0"
        For Each c As Char In str
            If IsNumeric(c) Then
                str2 &= c
            End If
        Next
        Return CLng(str2)
    End Function
    ''' <summary>
    ''' get numeric frequency string
    ''' </summary>
    ''' <param name="str">frequency string</param>
    ''' <returns>numeric frequency as a double </returns>
    Friend Function FreqDouble(ByVal str As String) As Double
        Dim str2 As String = ""
        Dim decSW As Boolean = False
        For Each c As Char In str
            If IsNumeric(c) Then
                str2 &= c
            ElseIf c = "."c Then
                If Not decSW Then
                    decSW = True
                    str2 &= c
                End If
            End If
        Next
        Return CDbl(str2)
    End Function

    Friend Function FormatSMeter(ByVal str As String) As String
        Return str
    End Function

    Friend ReadOnly Property DupEntryMsg As String
        Get
            Return Radios.Lexicon.Get("logging.log_entry.duplicate_suffix")
        End Get
    End Property
    Friend ReadOnly Property BadFreqMSG As String
        Get
            Return Radios.Lexicon.Get("logging.log_entry.bad_freq_suffix")
        End Get
    End Property
    Friend Function FormatFreqForRadio(ByVal str As String) As String
        ' Return 11-digit freq or nothing.
        Dim s() As String
        Dim st As String = ""
        Dim i As Integer = 0
        Dim err As Boolean = (str Is Nothing)
        If Not err Then
            Dim sep() As Char = {"."c}

            s = str.Split(sep, 3, StringSplitOptions.None)
            For Each st In s
                If st = "" OrElse Not IsNumeric(st) Then
                    err = True
                End If
                i += 1
            Next
            If (i = 3) AndAlso (s(2).IndexOf("."c) > -1) Then
                err = True
            End If
            If Not err Then
                ' They're all numeric.
                Select Case i
                    Case 1
                        ' just khz
                        st = s(0) & "000" ' hz = 0
                        If st.Length > FREQSIZE Then
                            err = True
                        End If
                    Case 2
                        ' khz, s(1), must be 1 to KHZSIZE (6) digits.  Pad to 3 if less.
                        st = s(1)
                        For i = st.Length + 1 To KHZSIZE
                            st &= "0"
                        Next
                        If st.Length > KHZSIZE OrElse s(0).Length > MHZSIZE Then
                            err = True
                        Else
                            st = st.Insert(0, s(0))
                        End If
                    Case 3
                        If s(0).Length > MHZSIZE OrElse s(1).Length <> 3 OrElse s(2).Length > 3 Then
                            err = True
                        Else
                            st = s(1) & s(2)
                            ' May need to expand this to KHZSIZE digits.
                            For i = st.Length + 1 To KHZSIZE
                                st &= "0"
                            Next
                            st = st.Insert(0, s(0))
                        End If
                End Select
                If Not err Then
                    ' pad with leading zeros.
                    For i = 1 To FREQSIZE - st.Length
                        st = st.Insert(0, "0")
                    Next
                End If
            End If
        End If
        If err Then
            Tracing.TraceLine($"FormatFreqForRadio: input='{str}' → error", TraceLevel.Info)
            Return Nothing
        Else
            Tracing.TraceLine($"FormatFreqForRadio: input='{str}' → '{st}'", TraceLevel.Info)
            Return st
        End If
    End Function
    ''' <summary>
    ''' convert a numeric frequency to a string for the radio
    ''' </summary>
    ''' <param name="intFreq">long integer frequency</param>
    ''' <returns>the number</returns>
    Friend Function FormatUlongFreqForRadio(ByVal intFreq As ULong) As String
        Dim str As String = CStr(intFreq)
        ' Needs to be 11 digits, pad on left with 0's.
        Dim pad As String = ""
        For i As Integer = str.Length To 11 - 1
            pad &= "0"
        Next
        Return pad & str
    End Function
    Friend Function UlongFreq(ByVal str As String) As ULong
        If str Is Nothing Then
            Return 0
        End If
        Dim rv As ULong
        Try
            rv = CULng(FormatFreqForRadio(str))
        Catch ex As Exception
            Tracing.TraceLine("ulongFreq error:" & str, TraceLevel.Error)
            rv = 0
        End Try
        Return rv
    End Function

    Friend Delegate Function awaitFuncDel() As Boolean
    Friend Function Await(func As awaitFuncDel, ms As Integer)
        Return Await(func, ms, 25)
    End Function
    ''' <summary>
    ''' Wait up to <paramref name="ms"/> milliseconds for a condition.
    ''' </summary>
    ''' <remarks>
    ''' <paramref name="ms"/> is a DEADLINE, not a count of sleeps — see
    ''' <c>JJTrace.Tracing.await</c>, which carries the reasoning (task #293).
    ''' The fourth copy of that loop. It has no callers today, which is exactly
    ''' why it was worth correcting rather than leaving: the next person to need
    ''' a wait in VB would have copied it.
    ''' </remarks>
    Friend Function Await(func As awaitFuncDel, ms As Integer, waitMS As Integer)
        Dim deadline As Long = Environment.TickCount64 + ms
        Dim rv As Boolean = func()
        While (Not rv) AndAlso (Environment.TickCount64 < deadline)
            Thread.Sleep(waitMS)
            rv = func()
        End While
        Return rv
    End Function

    ''' <summary>
    ''' (overloaded) Return true if hostname is valid.
    ''' It may be host colon port.
    ''' </summary>
    ''' <param name="host">the entire hostname</param>
    ''' <param name="name">returned hostname</param>
    ''' <param name="port">returned integer port (default is 23)</param>
    ''' <returns>true on success</returns>
    Friend Function IsValidHostname(host As String, ByRef name As String, ByRef port As Integer) As Boolean
        Dim rv As Boolean = (host <> vbNullString)
        name = host
        port = 23 ' default to telnet port#
        If Not rv Then
            Return rv
        End If

        Dim id As Integer = host.IndexOf(":") + 1
        If id > 0 Then
            If ((id < 2) Or (id >= host.Length)) OrElse _
               Not System.Int32.TryParse(host.Substring(id), port) Then
                rv = False
            Else
                name = host.Substring(0, id - 1)
            End If
        End If
        Return rv
    End Function
    Friend Function IsValidHostname(host As String) As Boolean
        Dim dummy1 As String = vbNullString
        Dim dummy2 As Integer = 0
        Return IsValidHostname(host, dummy1, dummy2)
    End Function

    ''' <summary>
    ''' If the value isn't empty, set the field to it.
    ''' Select all the text in the fld.
    ''' </summary>
    ''' <param name="fld">the screen field</param>
    ''' <param name="val">the string value</param>
    Friend Sub SelectFieldText(ByVal fld As TextBox, ByVal val As String)
        If val <> vbNullString Then
            fld.Text = val
        End If
        fld.SelectionStart = 0
        fld.SelectionLength = fld.Text.Length
    End Sub

    ''' <summary>
    ''' Open the Log Characteristics dialog.
    ''' </summary>
    ''' <remarks>
    ''' One body, two callers - the Logging menu's Log File Name route and
    ''' Ctrl+Shift+N (#310). It was inline in the GetLogFileName callout and had
    ''' to be shared once the hotkey stopped dead-ending in a stub; a second
    ''' copy is how the theOp lesson below gets re-learned.
    '''
    ''' The dialog reads theOp on load, and the other two callers
    ''' (LogClass.Open, PersonalInfo) set it first. This one historically did
    ''' not - on a session where neither of those had run yet, theOp was
    ''' Nothing, the dialog died on load, and the exception was swallowed
    ''' upstream, so the command looked like it did nothing at all (stub audit,
    ''' 2026-08-21).
    ''' </remarks>
    Friend Sub ShowLogCharacteristicsDialog()
        LogCharacteristics.theOp = CurrentOp
        If LogCharacteristics.ShowDialog() = DialogResult.OK Then ConfigContactLog()
    End Sub

    ''' <summary>
    ''' Open the full log entry form - every ADIF field and record navigation,
    ''' which the quick-entry pane does not have. Ctrl+Alt+L.
    ''' </summary>
    ''' <remarks>
    ''' #310. Ctrl+Alt+L reached a stub that traced and returned, while the very
    ''' same form was one Alt+C away the whole time: BringUpLogForm's live path
    ''' falls through to LogEntry.ShowDialog because the LoggingLogPanel bridge
    ''' it tests for is never assigned.
    '''
    ''' Carried over from the deleted Form1.OpenFullLogEntry: the no-log-file
    ''' guard, the new-entry-at-end position, and the spoken confirmation.
    ''' Form1 also offered to save an in-progress quick entry first, via
    ''' LoggingLogPanel.HasUnsavedEntry - that interface has no implementation
    ''' any more and LogEntryControl has no equivalent, so the prompt is not
    ''' reproduced. Reported rather than faked: an operator with a half-typed
    ''' entry gets no offer to save it.
    '''
    ''' Hides the main window around the modal the way BringUpLogForm does,
    ''' because that is the path demonstrably working today.
    ''' </remarks>
    Friend Sub OpenFullLogEntryForm()
        If ContactLog Is Nothing Then
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("logging.full_form.no_log_file"),
                VerbosityLevel.Critical, True)
            Return
        End If

        ' #814: opening the full form is an explicit log action, so a
        ' cancelled no-log-file choice is offered again.
        ContactLog.AskForLogFileAgain()
        LogEntry.FieldID = AdifTags.ADIF_Call
        LogEntry.FilePosition = -1
        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("logging.full_form.opening"), VerbosityLevel.Terse, True)

        Dim saveVisible = WpfMainWindow.Visible
        WpfMainWindow.Visible = False
        LogEntry.ShowDialog()
        WpfMainWindow.Visible = saveVisible
    End Sub

    ''' <summary>
    ''' get the descriptive string for this key
    ''' </summary>
    ''' <param name="k">the key</param>
    ''' <returns>the string</returns>
    ''' <remarks></remarks>
    Friend Function KeyString(ByVal k As Keys) As String
        Dim str As String
        Dim n As String = k.ToString
        Dim id As Integer = n.IndexOf(", ")
        If id > -1 Then
            ' Reformat the string.
            str = n.Substring(id + 2) & "-"
            str &= n.Substring(0, id)
        Else
            str = n
        End If
        Return str
    End Function

#Region "split VFOs"
    ''' <summary>
    ''' Split VFOs
    ''' </summary>
    ''' <remarks>
    ''' If set to false, the TXVFO is set to the RXVFO.
    ''' If set to true:
    ''' If already split, no action.
    ''' If RXVFO is 1 (was VFOB), TXVFO = 0 (was VFOA).
    ''' Otherwise TXVFO = 1, (was VFOB).
    ''' Thus if RXVFO is A or B, it works like it used to, otherwise TXVFO is B.
    ''' Only when that position names a slice (2026-12-18): with one slice,
    ''' split on is refused, and split off brings transmit back from a
    ''' position that names no slice. FlexBase.SplitTransmitVFO decides.
    ''' Both halves live on the rig (#1468 repair 1), IsSplit and ApplySplit,
    ''' so the road the Split field's keys take can be driven by a test.
    ''' </remarks>
    Friend Property SplitVFOs As Boolean
        Get
            Return RigControl.IsSplit
        End Get
        Set(value As Boolean)
            RigControl.ApplySplit(value)
        End Set
    End Property

    ''' <summary>
    ''' Show XMIT frequency
    ''' </summary>
    Friend Property ShowXMITFrequency As Boolean
        Get
            Return RigControl.ShowingXmitFrequency
        End Get
        Set(value As Boolean)
            ' Inform the rig
            RigControl.ShowingXmitFrequency = value
        End Set
    End Property

    ''' <summary>
    ''' Virtual Receive frequency using ShowXMITFrequency
    ''' </summary>
    Property RXFrequency As ULong
        Get
            Return RigControl.VirtualRXFrequency
        End Get
        Set(value As ULong)
            RigControl.VirtualRXFrequency = value
        End Set
    End Property

    Friend Sub changeSliceAudio(oldval As Integer, newval As Integer)
        ' unmute the new slice
        RigControl.SetVFOAudio(newval, True)

        ' mute the old slice if not being used.
        If (RigControl.RXVFO <> oldval) And (RigControl.TXVFO <> oldval) Then
            RigControl.SetVFOAudio(oldval, False)
        End If
    End Sub

    ' MemoryMode removed with AdjustVFO (#357): it had a setter delegate, a
    ' getter delegate, and no reader in the tree. Note AllRadios has its OWN
    ' unrelated MemoryMode derived from CurVFO - that one is live.
#End Region

    ' Region remote audio
#Region "remote audio"
    Private Const audioDevicesBasename As String = "audioDevices.xml"
    Friend AudioDevicesFile As String
    ' InputAudioDevice / OutputAudioDevice removed 2026-08-07 (QB Track B).
    ' They were write-only: the old picker assigned them and nothing ever read
    ' them back — FlexBase always re-reads audioDevices.xml through its own
    ' Devices instance. Two module-level fields that looked like the current
    ' selection but were not.

    ''' <summary>
    ''' Open the Audio Devices picker.
    ''' </summary>
    ''' <returns>True when radio audio has usable input and output devices afterwards.</returns>
    ''' <remarks>
    ''' QB Track B, 2026-08-07. This used to show the legacy devList form twice
    ''' in a row — input, then output — with no announcement that a second
    ''' dialog was coming, and cancelling the first still marched you into the
    ''' second. One accessible dialog now covers both, plus the alert and meter
    ''' devices, so there is one place to answer "which sound device does what".
    ''' </remarks>
    Friend Function GetNewAudioDevices() As Boolean
        Try
            Dim cfg = JJFlexWpf.AudioOutputConfig.Load(BaseConfigDir)
            Return JJFlexWpf.Dialogs.AudioDevicesDialog.ShowPicker(
                Nothing, AudioDevicesFile, cfg, Sub() cfg.Save(BaseConfigDir))
        Catch ex As Exception
            Tracing.TraceLine("GetNewAudioDevices failed: " & ex.Message, TraceLevel.Error)
            ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.startup.picker_failed", ("message", ex.Message)),
                                     VerbosityLevel.Critical, True)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' PC audio
    ''' </summary>
    Friend Property PCAudio As Boolean
        Get
            Dim rv As Boolean = False
            If RigControl IsNot Nothing Then
                rv = RigControl.PCAudio
            End If
            Return rv
        End Get
        Set(value As Boolean)
            If RigControl Is Nothing Then
                Return
            End If
            If RigControl.PCAudio <> value Then
                If value AndAlso Not EnsureAudioDevicesConfigured(True) Then
                    Return
                End If
                RigControl.PCAudio = value
            End If
        End Set
    End Property

    ''' <summary>
    ''' Gate every road to PC-audio-on through the same check: are there sound
    ''' devices for it to use?
    ''' </summary>
    ''' <remarks>
    ''' QB Track B, 2026-08-07. Three things changed here. The question is now
    ''' asked in words that say what is wrong and what pressing Yes will do —
    ''' "Audio devices are not configured" told an operator nothing about which
    ''' devices or why it mattered. The yes-branch opens the one accessible
    ''' picker instead of chaining two naked WinForms modals. And every outcome
    ''' speaks, including the one where the user says no, because a keystroke
    ''' that turns PC audio on and then silently does not is worse than one that
    ''' fails out loud.
    ''' </remarks>
    Friend Function EnsureAudioDevicesConfigured(prompt As Boolean) As Boolean
        If String.IsNullOrEmpty(AudioDevicesFile) Then
            Return True
        End If

        Try
            Dim devices As New JJPortaudio.Devices(AudioDevicesFile)
            Dim status As JJPortaudio.Devices.EnumerationStatus
            Dim enumMessage As String = Nothing
            If Not devices.Setup(status, enumMessage) Then
                ' No devices at all, or PortAudio would not start. There is
                ' nothing the picker could offer, so say the real reason.
                Tracing.TraceLine("EnsureAudioDevicesConfigured: enumeration failed, " & status.ToString(),
                                  TraceLevel.Error)
                ScreenReaderOutput.Speak(
                    If(String.IsNullOrEmpty(enumMessage),
                       Radios.Lexicon.Get("audio.startup.enumeration_failed"),
                       Radios.Lexicon.Get("audio.startup.enumeration_failed_detail", ("enumMessage", enumMessage))),
                    VerbosityLevel.Critical, True)
                Return False
            End If

            Dim inputDev = devices.GetConfiguredDevice(JJPortaudio.Devices.DeviceTypes.input)
            Dim outputDev = devices.GetConfiguredDevice(JJPortaudio.Devices.DeviceTypes.output)

            If (inputDev IsNot Nothing) AndAlso (outputDev IsNot Nothing) Then
                Return True
            End If

            ' Name what is missing. "Your headset is unplugged" and "you have
            ' never chosen a device" are different problems with different fixes.
            Dim savedInputName As String = Nothing, savedOutputName As String = Nothing
            Dim inputMissing = devices.IsSavedDeviceMissing(JJPortaudio.Devices.DeviceTypes.input, savedInputName)
            Dim outputMissing = devices.IsSavedDeviceMissing(JJPortaudio.Devices.DeviceTypes.output, savedOutputName)

            Dim detail As String
            If inputMissing OrElse outputMissing Then
                Dim gone = If(outputMissing, savedOutputName, savedInputName)
                detail = Radios.Lexicon.Get("audio.startup.device_missing", ("gone", gone))
            Else
                detail = Radios.Lexicon.Get("audio.startup.no_device_chosen")
            End If

            If Not prompt Then
                ScreenReaderOutput.Speak(detail, VerbosityLevel.Critical, True)
                Return False
            End If

            Dim msg = Radios.Lexicon.Get("audio.startup.choose_prompt", ("detail", detail), ("newline", vbCrLf))
            If MessageBox.Show(AppShellForm, msg, MessageHdr, MessageBoxButtons.YesNo, MessageBoxIcon.Information) <> DialogResult.Yes Then
                ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("audio.startup.declined"),
                    VerbosityLevel.Critical, True)
                Return False
            End If

            Return GetNewAudioDevices()
        Catch ex As Exception
            Tracing.TraceLine("Audio device check failed: " & ex.Message, TraceLevel.Error)
            ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.startup.could_not_start", ("message", ex.Message)),
                                     VerbosityLevel.Critical, True)
            Return False
        End Try
    End Function
#End Region

    ' region - internal errors
#Region "internal errors"
    ''' <summary>
    ''' Show an internal error
    ''' </summary>
    ''' <param name="num">internal error number</param>
    Friend Sub ShowInternalError(num As Integer)
        Dim text As String = InternalError & num
        Tracing.TraceLine("InternalError error:" & text, TraceLevel.Error)
        MessageBox.Show(AppShellForm, text, Radios.Lexicon.Get("connect.dialog.app_error_title"), MessageBoxButtons.OK)
    End Sub

    ' Internal errors.
    Friend ReadOnly Property InternalError As String
        Get
            Return Radios.Lexicon.Get("connect.session.internal_error_prefix")
        End Get
    End Property
    Friend Const MSReplace As Integer = 1 ' MemoryScan replace.
    Friend Const MSRemove As Integer = 2 ' MemoryScan remove
    Friend Const ScanReplace As Integer = 3 ' Scan replace.
    Friend Const ScanRemove As Integer = 4 ' Scan remove
    Friend Const MSReplaceAdd As Integer = 5 ' MemoryScan replace add.
    Friend Const ScanReplaceAdd As Integer = 6 ' Scan replace add.
    Friend Const MySplitERR As Integer = 7 ' LogEntry, escape at end of string
    Friend Const LogFldMismatch1 As Integer = 8 ' LogEntry.ShowEntries, field mismatch
    Friend Const LogFldMismatch2 As Integer = 9 ' LogEntry.Read, field mismatch
    Friend Const LogVersionErr As Integer = 10 ' bad data version.
    Friend Const ImportHangup As Integer = 11 ' Excessive looping in import().
    'Friend Const NoReadB4Update As Integer = 12
    Friend Const NoSession As Integer = 13 ' No log sessions are established.
    Friend Const MenuMalfunction As Integer = 14 ' the menu should be setup
    Friend Const LogHeaderVersionError As Integer = 15 ' bad log header version
    Friend Const BandProblem As Integer = 16 ' can't get a known band's data.
    Friend Const NoRigError As Integer = 17 ' no rig defined
    Friend Const DupValueError As Integer = 18 ' adding a duplicate CommandValue.
    Friend Const BadMessageIDError As Integer = 19 ' bad cw message id when sending.
    Friend Const DupNotFoundError As Integer = 20 ' dup key element not found.
    Friend Const SessionADIFNotFound As Integer = 21 ' required session.FieldDictionary item not found.
    Friend Const BadCommandID As Integer = 22 ' invalid CommandID.
#End Region

#Region "Form1 → globals migration (Sprint 11 Phase 11.8)"

    ' Constants moved from Form1
    Private ReadOnly Property notConnected As String
        Get
            Return Radios.Lexicon.Get("connect.radio.not_connected")
        End Get
    End Property

    ' Screen saver state — saved on startup, restored on exit.
    Private onExitScreenSaver As Boolean

    Private Function setScreenSaver(val As Boolean) As Boolean
        Dim orig As Boolean = JJLogIO.ScreenSaver.GetScreenSaverActive
        JJLogIO.ScreenSaver.SetScreenSaverActive(val)
        Return orig
    End Function

    Private Sub turnTracingOff()
        If BootTrace Then
            ' Keep tracing on for connection debugging
            'Tracing.TraceLine("Boot tracing off")
            'Tracing.On = False
            'BootTrace = False
        End If
    End Sub

    Private Function currentOperatorName() As String
        Return CurrentOp.UserBasename
    End Function

    ''' <summary>
    ''' The current operator's callsign as entered under Radio, Operators, read
    ''' when asked (#335). Empty when there is no operator or no callsign, which
    ''' the transmit gate reads as none.
    ''' </summary>
    Private Function currentOperatorCallsign() As String
        If CurrentOp Is Nothing Then Return ""
        Return If(CurrentOp.callSign, "")
    End Function

    ''' <summary>
    ''' The transmit rules' verdict, asked by the radio layer at its keying
    ''' chokepoints and by the push to talk doors for the reason (#1310, #1307):
    ''' Home's FreqOutHandlers holds the operator's licence and is the one judge.
    ''' No Home yet admits, as the lockout always has.
    ''' </summary>
    Private Function judgeTransmitHere(sixtyMeterRule As Boolean) As Radios.TransmitVerdict
        Dim handlers = WpfMainWindow?.FreqHandlers
        If handlers Is Nothing Then Return Radios.TransmitVerdict.Allowed
        Return handlers.JudgeTransmitHere(sixtyMeterRule)
    End Function

    ''' <summary>
    ''' The operator's licence settings, for the radio layer's transmit holds
    ''' (the power caps and the 60 m filter hold): the same LicenseConfig the
    ''' transmit rules judge with. Nothing when Home is not built yet, and the
    ''' holds then lower nothing and put nothing back (Dummy Load mode aside).
    ''' </summary>
    Private Function operatorLicenseForHolds() As Radios.LicenseConfig
        Return WpfMainWindow?.FreqHandlers?.License
    End Function

    ''' <summary>
    ''' Show the one-time "Try Modern UI?" prompt for existing operators
    ''' who predate the UIMode feature.
    ''' </summary>
    Friend Sub CheckUIModUpgradePrompt()
        If CurrentOp Is Nothing Then Return
        If CurrentOp.UIModeDismissed Then Return

        CurrentOp.UIModeDismissed = True

        Dim msg As String = Radios.Lexicon.Get("connect.ui_mode.prompt_body", ("newline", vbCrLf))
        Dim result = MessageBox.Show(AppShellForm, msg, Radios.Lexicon.Get("connect.ui_mode.prompt_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Information)
        If result = DialogResult.Yes Then
            CurrentOp.UIModeSetting = CInt(UIMode.Modern)
        Else
            CurrentOp.UIModeSetting = CInt(UIMode.Classic)
        End If

        Operators.UpdateCurrentOp()
    End Sub

    ''' <summary>
    ''' Operator change handler — wired to Operators.ConfigEvent, and the
    ''' ONLY handler of it (#1072). It announces the change through
    ''' Radios.OperatorChange, and every per-operator store follows from there,
    ''' registered once, in order: this module's own (below, in
    ''' FollowTheOperatorHere), then the ones ApplicationEvents registers.
    ''' Moved from Form1 during Sprint 11 Phase 11.8.
    ''' </summary>
    Private Sub operatorChanged(sender As Object, e As ConfigArgs)
        Radios.OperatorChange.Announce(BaseConfigDir, currentOperatorUniqueName())
    End Sub

    ''' <summary>The current operator's unique name, which names every per-operator file; Nothing with no operator.</summary>
    Friend Function currentOperatorUniqueName() As String
        Return If(CurrentOp Is Nothing, Nothing, PersonalData.UniqueOpName(CurrentOp))
    End Function

    ''' <summary>Every listed operator's unique name, for the once-only carry-overs at the first start after an upgrade (#1106).</summary>
    Private Function allOperatorUniqueNames() As List(Of String)
        Dim names As New List(Of String)
        If Operators Is Nothing Then Return names
        For i As Integer = 0 To Operators.Length - 1
            names.Add(PersonalData.UniqueOpName(Operators(i)))
        Next
        Return names
    End Function

    ''' <summary>
    ''' The followers this module owns (#1072): what used to be the body of
    ''' operatorChanged, in the same order. Registered once, at startup, before
    ''' the handler is wired.
    ''' </summary>
    Private Sub FollowTheOperatorHere()
        Radios.OperatorChange.Follow("contact log",
            Sub(op)
                If CurrentOp Is Nothing Then Return
                While (ContactLog IsNot Nothing) AndAlso (Not ContactLog.Cleanup)
                End While
                ConfigContactLog()
            End Sub)

        ' The connected radio's own per-operator state: the keyer setup
        ' (#879) and the pan adapter's folder (#1072).
        Radios.OperatorChange.Follow("the connected radio (keyer setup, pan adapter)",
            Sub(op)
                If RigControl IsNot Nothing Then RigControl.OperatorChangeHandler()
            End Sub)

        ' Apply the new operator's UI mode preference via WPF.
        Radios.OperatorChange.Follow("UI mode",
            Sub(op)
                If WpfMainWindow Is Nothing Then Return
                Dim preferredMode = If(CurrentOp Is Nothing, UIMode.Classic, CurrentOp.CurrentUIMode)
                WpfMainWindow.ApplyUIMode(CType(preferredMode, JJFlexWpf.MainWindow.UIMode))
            End Sub)
    End Sub

    ' ── Radio open / close ──────────────────────────────────

    Private Enum AutoConnectStartupResult
        ShowSelector
        Connected
        Failed
        UserCancelled
    End Enum

    Private _autoConnectConfig As Radios.AutoConnectConfig

    ''' <summary>
    ''' Attempts to auto-connect to a saved radio on startup.
    ''' </summary>
    Private Function TryAutoConnectOnStartup() As AutoConnectStartupResult
        Try
            Dim operatorName = PersonalData.UniqueOpName(CurrentOp)
            _autoConnectConfig = Radios.AutoConnectConfig.Load(BaseConfigDir, operatorName)

            If Not _autoConnectConfig.ShouldAutoConnect Then
                Tracing.TraceLine("TryAutoConnectOnStartup: no auto-connect configured", TraceLevel.Info)
                Return AutoConnectStartupResult.ShowSelector
            End If

            Tracing.TraceLine("TryAutoConnectOnStartup: attempting " & _autoConnectConfig.RadioName, TraceLevel.Info)

            ' The other way the launch wait ends. Auto-connect skips the
            ' discovery window entirely and speaks for itself immediately
            ' below, so the startup progress voice has done its job and must
            ' not talk over the announcement that names the radio.
            Radios.ProgressVoice.Stop("auto-connect taking over")

            ' Announce only when auto-connect actually fires; when it's off the
            ' selector opens silently. Critical + interrupt so it always speaks --
            ' the connecting window's own phase speech is verbosity-gated and
            ' won't reliably name the radio.
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.autoconnect.startup_announce", ("radioName", _autoConnectConfig.RadioName)),
                VerbosityLevel.Critical, True)

            ' Same connecting window as a manual connect. Without it, auto-connect
            ' was seconds of pure silence -- no phase announcements, no counting
            ' earcons -- and a blind user has no evidence the app is doing anything.
            ' The form also gives the attempt a cancel target while it runs.
            Radios.ConnectionProfiler.Current = New Radios.ConnectionProfiler()
            ' This route closes the window itself, onto the shell when the
            ' operator cancels (CloseStartupConnectingWindow), so a cancelled
            ' window waits for that rather than for a ceiling (repair 1).
            ShowConnectingFormOnOwnThread(_autoConnectConfig.RadioName, Radios.ConnectionProfiler.Current,
                                          routeClosesIt:=True)
            Dim startupAttempt = _connectAttempt

            NewRigControl("startup auto-connect")

            ' Wire account selector for SmartLink remote auto-connect
            RigControl.ShowAccountSelector = Function(mgr)
                                                 Dim accounts = mgr.Accounts
                                                 If accounts.Count = 0 Then
                                                     Return (True, Nothing, True)
                                                 End If
                                                 Dim best = accounts.OrderByDescending(Function(a) a.LastUsed).First()
                                                 Return (False, best, True)
                                             End Function

            ' Off the UI thread (#402): a slow or unreachable radio makes
            ' TryAutoConnect block for its full leg budget, and startup was
            ' frozen solid for it.
            Dim startupRig = RigControl
            ' Escape before the rig existed, or before it dials (repair round
            ' 4): the attempt is cancelled, and nothing is dialled.
            Dim connected = False
            If startupAttempt.Cancelled Then
                Tracing.TraceLine("TryAutoConnectOnStartup: the operator cancelled before the radio was dialled; not dialled", TraceLevel.Info)
            Else
                connected = RunConnectPhaseOffUiThread("StartupAutoConnect", Function() startupRig.TryAutoConnect(_autoConnectConfig))
            End If

            If connected Then
                Tracing.TraceLine("TryAutoConnectOnStartup: success", TraceLevel.Info)
                ' The Connecting window stays UP (Sprint 45 Track A). The auto
                ' connect has brought the session up; the station-name wait and
                ' the slice setup - where the time goes, and what this window
                ' narrates on the manual route - run next in openTheRadio, whose
                ' own comment has said "already up from TryAutoConnect" all
                ' along. Closing it here left that stretch silent, AND put the
                ' foreground on whatever was behind us for the moment before
                ' the shell appeared. openTheRadio closes it once the open has
                ' resolved, exactly as it does for the picker's.
                Return AutoConnectStartupResult.Connected
            End If

            ' A SmartLink sign-in the operator cancelled is not a failure
            ' (#1244): "Login cancelled" has been said, and a box titled
            ' Auto-Connect Failed, saying the radio is not available, would
            ' contradict it. The same landing as that box's own Cancel.
            ' Nor is Escape on the Connecting window (#1436, repair round 2):
            ' the walk ended because the operator asked it to, and says so in
            ' no box and no sentence. Decided BEFORE the window closes (repair
            ' 1), because it decides where the window closes onto.
            Dim endedByOperator = Radios.ConnectingCancelClose.StartupConnectEndedByOperator(
                startupAttempt.Cancelled, startupRig.SignInCancelledByOperator, startupRig.CancelRequested, startupRig.SmartLinkLegCancelled)
            ' Its attempt ends with its window (repair round 8, Codex's re-check
            ' of round 7): a Try Again installs its new rig before its own
            ' window exists, and a callback of this window still in flight must
            ' find its attempt retired, not current, by then.
            CloseStartupConnectingWindow(endedByOperator, "startup auto-connect")

            If endedByOperator Then
                Tracing.TraceLine($"TryAutoConnectOnStartup: the operator cancelled the {If(startupRig.SignInCancelledByOperator, "SmartLink sign-in", "connect")}; no failure box", TraceLevel.Info)
                _connectAttempt = Nothing
                RigControl.Dispose()
                RigControl = Nothing
                Return AutoConnectStartupResult.UserCancelled
            End If

            Tracing.TraceLine("TryAutoConnectOnStartup: failed, showing dialog", TraceLevel.Info)
            ' QB Track L: hand the dialog the classified failure evidence
            ' (Track D's report) so it states WHY, not just who. Bare wording
            ' only when no report was filed.
            ' The one-time SmartLink tier offer comes first (the tiers work):
            ' a Yes is a Try Again under the newly saved tier.
            Dim dialogResult = If(OfferHigherSmartLinkTier(RigControl, "startup auto-connect"),
                Radios.AutoConnectFailedResult.TryAgain,
                Radios.AutoConnectFailedDialog.ShowDialog(
                    Nothing, _autoConnectConfig.RadioName, RigControl?.LastConnectFailureAdvice))

            Select Case dialogResult
                Case Radios.AutoConnectFailedResult.TryAgain
                    ' Repair round 1 (Codex's B2): the Try Again is a walk of
                    ' its own, and when it gives up on a tier refusal the
                    ' once-per-connect offer is put here; a Yes tries once
                    ' more under the raised tier, on a fresh radio object.
                    Dim tierRaised As Boolean
                    Do
                        If tierRaised Then Tracing.TraceLine("startup auto-connect: trying again under the raised tier", TraceLevel.Info)
                        NewRigControl("startup auto-connect, try again")
                        Radios.ConnectionProfiler.Current = New Radios.ConnectionProfiler()
                        ShowConnectingFormOnOwnThread(_autoConnectConfig.RadioName, Radios.ConnectionProfiler.Current,
                                                      routeClosesIt:=True)   ' as above (repair 1)
                        Dim tryAgainAttempt = _connectAttempt
                        Dim tryAgainRig = RigControl
                        connected = False
                        If Not tryAgainAttempt.Cancelled Then
                            connected = RunConnectPhaseOffUiThread("StartupAutoConnectRetry", Function() tryAgainRig.TryAutoConnect(_autoConnectConfig))
                        End If
                        If connected Then
                            ' Stays up through the open, as above.
                            Return AutoConnectStartupResult.Connected
                        End If
                        ' As above (#1244, #1436): the operator cancelled the sign-in or
                        ' the connect, decided before the window closes (repair 1); the
                        ' attempt is retired with its window, as above (repair round 8).
                        Dim tryAgainEndedByOperator = Radios.ConnectingCancelClose.StartupConnectEndedByOperator(
                            tryAgainAttempt.Cancelled, tryAgainRig.SignInCancelledByOperator, tryAgainRig.CancelRequested, tryAgainRig.SmartLinkLegCancelled)
                        CloseStartupConnectingWindow(tryAgainEndedByOperator, "startup auto-connect, try again")
                        If tryAgainEndedByOperator Then
                            Tracing.TraceLine($"TryAutoConnectOnStartup: try again ended by the operator cancelling the {If(tryAgainRig.SignInCancelledByOperator, "SmartLink sign-in", "connect")}", TraceLevel.Info)
                            _connectAttempt = Nothing
                            RigControl.Dispose()
                            RigControl = Nothing
                            Return AutoConnectStartupResult.UserCancelled
                        End If
                        tierRaised = OfferHigherSmartLinkTier(tryAgainRig, "startup auto-connect, try again")
                    Loop While tierRaised
                    RigControl.Dispose()
                    RigControl = Nothing
                    Return AutoConnectStartupResult.Failed

                Case Radios.AutoConnectFailedResult.DisableAutoConnect
                    _autoConnectConfig.Enabled = False
                    _autoConnectConfig.Save(BaseConfigDir, operatorName)
                    RigControl.Dispose()
                    RigControl = Nothing
                    Return AutoConnectStartupResult.ShowSelector

                Case Radios.AutoConnectFailedResult.ChooseAnotherRadio
                    RigControl.Dispose()
                    RigControl = Nothing
                    Return AutoConnectStartupResult.Failed

                Case Else
                    RigControl.Dispose()
                    RigControl = Nothing
                    Return AutoConnectStartupResult.UserCancelled
            End Select

            Return AutoConnectStartupResult.ShowSelector
        Catch ex As Exception
            Tracing.TraceLine("TryAutoConnectOnStartup exception: " & ex.Message, TraceLevel.Error)
            _connectingForm?.CloseForm()
            _connectingForm = Nothing
            _connectAttempt = Nothing   ' retired with its window (repair round 8)
            If RigControl IsNot Nothing Then
                RigControl.Dispose()
                RigControl = Nothing
            End If
            Return AutoConnectStartupResult.ShowSelector
        End Try
    End Function

    Private radioSelected As DialogResult

    ''' <summary>
    ''' The itinerary of the connect currently being set up, still holding the
    ''' paths that have NOT been tried.
    '''
    ''' <para>It lives at module scope on purpose (task #284). The walk used to
    ''' be a local list inside <see cref="wpfSelectorProc"/>, so it ceased to
    ''' exist the moment the loop returned — and the loop returns as soon as a
    ''' leg's SESSION connects, which is up to a minute before anyone knows
    ''' whether the radio actually opened. When the open then failed there was
    ''' no itinerary left to walk on with, and the operator's only move was
    ''' Alt+F4. He made it, twice.</para>
    '''
    ''' <para>Plain data — serial, bandwidth flag, list, index. Nothing in it
    ''' is a radio or a session, so a torn-down connection cannot take it
    ''' with it.</para>
    ''' </summary>
    Private _pendingWalk As Radios.ConnectWalk

    ''' <summary>
    ''' The one-time SmartLink tier offer has been put to the operator on this
    ''' connect (the tiers work, repair round 1). Reset where openTheRadioCore
    ''' begins a connect; set by <see cref="OfferHigherSmartLinkTier"/>. A
    ''' refusal can be reached at several walk ends on one connect (the
    ''' selector's walk, the walk resumed after a failed open, the retry
    ''' ladders), and the operator is asked once, at the first.
    ''' </summary>
    Private _tierOfferAskedThisConnect As Boolean

    ''' <summary>
    ''' Handler for FlexBase.RadioFound events, dispatches to the WPF dialog.
    ''' </summary>
    Private _wpfRadioFoundCallback As Action(Of JJFlexWpf.Dialogs.RadioListItem)
    Private _connectingForm As ConnectingForm
    Private _connectingFormThread As Threading.Thread

    ''' <summary>
    ''' Spin up the connecting modal on its own STA message-pump thread so Escape /
    ''' X / Alt+F4 respond even while RigControl.Start() blocks the main UI thread
    ''' in its station-name-wait loop. The cancel callback flips a thread-safe flag
    ''' (FlexBase.RequestCancel) that Start() polls and exits fast.
    ''' Returns once the form's Shown event has fired so subsequent UpdateStatus
    ''' / CloseForm calls have a valid window handle.
    ''' </summary>
    ''' <param name="lead">
    ''' The picker's own "Connecting to X over SmartLink" sentence, carried into
    ''' this window's opening line. See ConnectingForm and task #93.
    ''' </param>
    ''' <summary>
    ''' Managed id of the thread the UI lives on. Captured at the top of
    ''' MyApplication_Startup — the Startup event, ShellForm creation and the
    ''' message loop all run on that one thread — so it is set before any path
    ''' can reach a connect. <see cref="RunConnectPhaseOffUiThread"/> keys off
    ''' this rather than Application.MessageLoop, because the startup connect
    ''' runs BEFORE the message loop exists and still runs on the UI thread
    ''' (#402, second lockout, 2026-08-29).
    ''' </summary>
    Friend UiThreadId As Integer = -1

    ''' <summary>
    ''' Run one blocking piece of the connect phase on a worker thread while
    ''' THIS thread keeps pumping messages.
    '''
    ''' <para><b>Why (#402):</b> Start()'s station-name wait is a Thread.Sleep
    ''' poll with a 45-second budget, and the retry ladder runs it up to three
    ''' times — all of it, until now, ON THE MAIN UI THREAD. For those minutes
    ''' the main window answered no messages: no speech, no keyboard, no way
    ''' for a screen reader to even query the app. The ConnectingForm survives
    ''' on its own thread and its progress voice kept talking into a dead
    ''' application; Noel had to kill the process. A slow connect must be
    ''' something the operator can hear and cancel, not a lockout — whatever
    ''' the slowness's cause, now or later.</para>
    '''
    ''' <para><b>Reentrancy is not new here.</b> Start() could already pump
    ''' (error dialogs), and the callers defend: the rig is captured into a
    ''' local before Start, cancel paths tolerate CloseTheRadio running
    ''' mid-flight, and openTheRadio itself is now guarded against reentry.
    ''' Interactive pieces (the walk's sign-in leg, the picker, WPF wiring)
    ''' deliberately stay OFF the worker — only self-contained blocking work
    ''' goes through here.</para>
    ''' </summary>
    Private Function RunConnectPhaseOffUiThread(Of T)(label As String, work As Func(Of T)) As T
        ' Only the UI thread needs rescuing; any other caller (the Connection
        ' Tester's worker, future background flows) just runs the work where
        ' it stands.
        '
        ' Decided by THREAD IDENTITY, captured at startup — NOT by
        ' Application.MessageLoop. MessageLoop answers "is a WinForms message
        ' loop running on this thread RIGHT NOW", which is False for the whole
        ' of MyApplication_Startup — and the startup connect (auto-connect,
        ' the first picker, the retry ladder) runs exactly there, on the very
        ' thread that becomes the message-loop thread the moment startup
        ' returns. On 2026-08-29 that guard quietly ran the entire connect
        ' phase inline: a 45-second station-name wait, three failures over 132
        ' seconds, zero ConnectPhase workers in the trace, no speech, no keys,
        ' no cancel — indistinguishable from a crash (#402). The windows shown
        ' during startup belong to this thread just as much as they do once
        ' the loop is running, so "no loop yet" must mean pump, not block.
        '
        ' Unknown identity (UiThreadId still -1) also pumps: DoEvents on a
        ' thread that owns no windows is a cheap no-op per iteration and the
        ' work still completes on the worker, while running inline wrongly is
        ' the 45-second lockout this function exists to end. The safe default
        ' is the one that cannot freeze the operator out.
        If UiThreadId >= 0 AndAlso Environment.CurrentManagedThreadId <> UiThreadId Then Return work()

        Dim result As T = Nothing
        Dim err As Exception = Nothing
        ' Not disposed deliberately: the worker's Set() in its Finally could
        ' race a deterministic Dispose here, and an exception on a background
        ' thread takes the whole process down. A signalled, short-lived event
        ' is cheap to leave to the collector.
        Dim done As New Threading.ManualResetEventSlim(False)
        Dim worker As New Threading.Thread(
            Sub()
                Try
                    result = work()
                Catch ex As Exception
                    err = ex
                Finally
                    done.Set()
                End Try
            End Sub)
        worker.IsBackground = True
        worker.Name = "ConnectPhase:" & label
        worker.Start()
        While Not done.Wait(25)
            Application.DoEvents()
        End While
        ' Surface the worker's exception on the calling thread so
        ' openTheRadio's Catch handles it exactly as it always has.
        If err IsNot Nothing Then Throw err
        Return result
    End Function

    ''' <summary>True while openTheRadio's connect phase is in flight. With the
    ''' UI thread pumping during that phase (#402), a second activation of the
    ''' connect flow could otherwise start a second picker mid-connect.</summary>
    Private _connectPhaseActive As Boolean = False

    ''' <summary>
    ''' One connect attempt: what the Connecting window's Escape cancels (#1405,
    ''' #1436, repair round 4, Codex's blocker). The rig's own cancel flag dies
    ''' with the rig, and a retry builds a new one with the flag clear, so an
    ''' Escape during the auto-connect retry's two-second pause was forgotten
    ''' and the new rig dialled. The cancel now belongs to the attempt, which
    ''' outlives every rig it builds; set from the window's own thread.
    ''' </summary>
    Friend NotInheritable Class ConnectAttempt
        Private ReadOnly _gate As New Object()
        Private _cancelled As Integer
        Private _committed As Boolean
        Public ReadOnly Property Cancelled As Boolean
            Get
                Return Threading.Volatile.Read(_cancelled) <> 0
            End Get
        End Property

        ''' <summary>
        ''' The window's cancel, decided (repair round 8): True when it won,
        ''' False when an open of this attempt was already committed. One race
        ''' with <see cref="TryCommit"/>, with one winner.
        ''' </summary>
        Public Function TryCancel() As Boolean
            SyncLock _gate
                If _committed Then Return False
                Threading.Interlocked.Exchange(_cancelled, 1)
                Return True
            End SyncLock
        End Function

        ''' <summary>An open of this attempt commits, unless its cancel came first. Asked by the rig under its own open gate.</summary>
        Public Function TryCommit() As Boolean
            SyncLock _gate
                If Threading.Volatile.Read(_cancelled) <> 0 Then Return False
                _committed = True
                Return True
            End SyncLock
        End Function
    End Class

    ''' <summary>The attempt whose Connecting window was shown last; ended when that window closes onto the shell.</summary>
    Private _connectAttempt As ConnectAttempt

    ''' <summary>The operator pressed Escape on this attempt's Connecting window, whichever rig was in hand then.</summary>
    Private Function ConnectAttemptCancelled() As Boolean
        Dim attempt = _connectAttempt
        Return attempt IsNot Nothing AndAlso attempt.Cancelled
    End Function

    ''' <summary>
    ''' The operator cancelled the connect <paramref name="rig"/> serves: the
    ''' attempt's Escape, or the rig's own (#1405, #1436, repair round 6). Asked
    ''' where a dial's or an open's answer is written to the connection
    ''' history, AFTER that answer: a dial or open already under way when Escape
    ''' was pressed ends as cancelled, not as a failure in the history.
    ''' </summary>
    ''' <summary>An open commits for the current attempt, unless that attempt's Escape won first (repair round 8). No attempt: nothing to refuse.</summary>
    Private Function ConnectAttemptCommits() As Boolean
        Dim attempt = Threading.Volatile.Read(_connectAttempt)
        Return attempt Is Nothing OrElse attempt.TryCommit()
    End Function

    Private Function OperatorCancelledThisConnect(rig As FlexBase) As Boolean
        If ConnectAttemptCancelled() Then Return True
        Return rig IsNot Nothing AndAlso rig.CancelRequested
    End Function

    Private Sub ShowConnectingFormOnOwnThread(radioName As String, profiler As Radios.ConnectionProfiler,
                                              Optional lead As String = Nothing,
                                              Optional routeClosesIt As Boolean = False)
        Dim ready As New Threading.ManualResetEventSlim(False)
        ' A new window is a new attempt (repair round 4): its Escape cancels
        ' the attempt first, so a rig not yet built, or built after it, is
        ' still cancelled.
        Dim attempt As New ConnectAttempt()
        _connectAttempt = attempt
        ' And an earlier attempt's cancel sentence is history now (#1453): one
        ' no landing said is dropped, one already said is retired, and a late
        ' one from an older window is refused, so none is said into this one.
        Radios.ConnectBriefing.Current.BeginAttempt(attempt)
        Dim cancelCallback As Func(Of Boolean) = Function() As Boolean
                                           ' Decided first (repair round 8): a cancel that
                                           ' loses to the open's commit cancels nothing and
                                           ' says nothing; the radio stays open.
                                           If Not attempt.TryCancel() Then
                                               Tracing.TraceLine("ConnectingForm cancel callback: the open was already committed; the radio stays open", TraceLevel.Info)
                                               Return False
                                           End If
                                           Try
                                               ' Only while this window's attempt is still the current one
                                               ' (repair round 7, Codex's re-check of round 6): a callback
                                               ' that resumes after its attempt ended and a new connect
                                               ' installed its own rig must not cancel that rig. The rig is
                                               ' read first, so a new attempt installed after this question
                                               ' leaves only the old rig in hand.
                                               Dim rc = RigControl
                                               If rc IsNot Nothing AndAlso ReferenceEquals(Threading.Volatile.Read(_connectAttempt), attempt) Then
                                                   ' The attempt's cancel won, so this rig's commit,
                                                   ' which asks the attempt under the rig's gate,
                                                   ' cannot win after it; the rig's answer agrees.
                                                   If Not rc.TryCancelOpen() Then
                                                       Tracing.TraceLine("ConnectingForm cancel callback: the rig had committed an open its attempt never agreed to; the radio stays open", TraceLevel.Warning)
                                                       Return False
                                                   End If
                                               ElseIf rc IsNot Nothing Then
                                                   Tracing.TraceLine("ConnectingForm cancel callback: its attempt is no longer the current one; the current rig is not cancelled", TraceLevel.Info)
                                               End If
                                           Catch ex As Exception
                                               Tracing.TraceLine("ConnectingForm cancel callback: " & ex.Message, TraceLevel.Error)
                                           End Try
                                           Return True
                                       End Function

        ' Owned by the shell when the shell has a window to own it with. On the
        ' menu route it does. On the launch route it has no handle yet - the
        ' shell is not shown until mid-connect - and openTheRadio adopts the
        ' form at that moment (ConnectingForm.AdoptOwner). Read here, on the UI
        ' thread, and carried across to the form's thread as a value.
        Dim ownerHandle = If(AppShellForm Is Nothing, IntPtr.Zero, AppShellForm.NativeHandle)

        _connectingFormThread = New Threading.Thread(
            Sub()
                Dim form As ConnectingForm = Nothing
                Try
                    form = New ConnectingForm(radioName, cancelCallback, profiler, lead, ownerHandle, routeClosesIt)
                    form.SetLandingAttempt(attempt)   ' #1453: a won cancel's sentence belongs to this attempt
                    AddHandler form.Shown, Sub(sender, e) ready.Set()
                    _connectingForm = form
                    Application.Run(form)
                Catch ex As Exception
                    Tracing.TraceLine("ConnectingForm thread: " & ex.Message, TraceLevel.Error)
                Finally
                    ready.Set()
                    ' Only THIS thread's window (#1453, repair 2): an old window's
                    ' thread that ends late, after a Try Again has published its
                    ' new window, must not erase the new one's reference, or that
                    ' window, cancelled, would wait with nobody left to close it.
                    If form IsNot Nothing Then Threading.Interlocked.CompareExchange(Of ConnectingForm)(_connectingForm, Nothing, form)
                    ' The window is gone (#1453): Application.Run returns only after
                    ' it was destroyed and the foreground passed on, so a cancel's
                    ' sentence it carried may now be said by Home's landing. Not if
                    ' the loop ended by throwing with the window still there: the
                    ' sentence then waits, and the next attempt drops it.
                    Try
                        If form Is Nothing OrElse form.IsDisposed OrElse Not form.IsHandleCreated Then
                            Radios.ConnectBriefing.Current.ConnectingWindowGone(attempt)
                        Else
                            Tracing.TraceLine("ConnectingForm thread: its loop ended with the window still there; a carried cancel sentence is not released", TraceLevel.Warning)
                        End If
                    Catch ex As Exception
                        Tracing.TraceLine("ConnectingForm thread: " & ex.Message, TraceLevel.Error)
                    End Try
                End Try
            End Sub)
        _connectingFormThread.SetApartmentState(Threading.ApartmentState.STA)
        _connectingFormThread.IsBackground = True
        _connectingFormThread.Name = "ConnectingForm"
        _connectingFormThread.Start()
        ' Wait briefly so the form is shown (handle created) before any
        ' UpdateStatus / CloseForm BeginInvoke calls land. 2 s ceiling avoids
        ' deadlock if something goes wrong constructing the form.
        ready.Wait(2000)
    End Sub

    ''' <summary>
    ''' Close the Connecting window so that the foreground lands on the SHELL -
    ''' the window the operator is about to be in - and nowhere else.
    ''' </summary>
    ''' <remarks>
    ''' <para><b>#545, measured 2026-09-05 on the launch route.</b> Track A made
    ''' the shell the Connecting window's Win32 owner and showed the shell
    ''' mid-connect without activation, expecting Windows to activate the owner
    ''' when the owned foreground window closed. The trace, with the operator
    ''' listening: the shell SHOWN at 48544 ms, Connecting GONE at 49091, and
    ''' at 49092 the foreground on File Explorer, which his screen reader began
    ''' to announce. Enabled, visible, owned - and still not chosen. So the
    ''' hand-over is no longer left to the window manager: ConnectingForm hands
    ''' the foreground to its owner itself as it closes
    ''' (ConnectingForm.HandForegroundToOwner), and THIS is the one place that
    ''' makes sure the owner exists and is visible before asking it to.</para>
    ''' <para>Three things, in an order that matters. The shell is shown
    ''' (without activation) if it is not visible yet - on the launch route a
    ''' FAILED connect reached the close with the shell still hidden, so the
    ''' foreground fell to Explorer and the failure verdict was spoken into the
    ''' shell's later arrival. Then the form adopts the shell as owner, which is
    ''' a no-op when it already has. Then it is asked to close, and on its way
    ''' out it moves the foreground to the shell while it still holds it. The
    ''' two calls to the form are BeginInvoke'd onto its own thread in that
    ''' order, so adopt runs before close.</para>
    ''' <para><b>Not used where the successor is not the shell.</b>
    ''' TryAutoConnectOnStartup's failure paths close the Connecting window and
    ''' then raise the Auto-Connect Failed dialog; showing the shell there would
    ''' fire ShellForm.OnShown 250 ms later, and its FocusHome would pull
    ''' activation out of that modal on the same thread - the 2026-08-04 live
    ''' find, re-created. Those sites keep the plain close and are recorded in
    ''' the task register as the remaining gap of this class.</para>
    ''' </remarks>
    Private Sub CloseConnectingWindowOntoTheShell(why As String)
        _connectAttempt = Nothing   ' the attempt ends with its window (repair round 4)
        Dim form = _connectingForm
        _connectingForm = Nothing
        If form Is Nothing Then Return

        Dim shell = AppShellForm
        If shell IsNot Nothing Then
            If Not shell.Visible Then
                Tracing.TraceLine($"CloseConnectingWindow ({why}): shell not yet visible - showing it without activation so the close has a window of ours to land on", TraceLevel.Info)
                shell.ShowWithoutActivating()
                Radios.ConnectionProfiler.Current?.RecordEvent("shellform_shown")
            End If
            form.AdoptOwner(shell.NativeHandle)
        Else
            Tracing.TraceLine($"CloseConnectingWindow ({why}): no shell - the close will land wherever Windows puts it", TraceLevel.Warning)
        End If

        Tracing.TraceLine($"CloseConnectingWindow ({why}): closing the Connecting window onto the shell", TraceLevel.Info)
        form.CloseForm()
    End Sub

    ''' <summary>
    ''' Close a startup auto-connect's Connecting window (or its Try Again's)
    ''' when the walk ended without a connection, onto the window that comes
    ''' next (repair 1). The successor is <see cref="Radios.ConnectingCancelClose.StartupSuccessor"/>'s.
    ''' </summary>
    ''' <remarks>
    ''' <para><b>Cancelled by the operator: onto the shell.</b> Nothing else of
    ''' ours follows a cancel, and the shell is still hidden here, so the plain
    ''' close this route used to make destroyed a window with no owner and the
    ''' foreground fell to whatever was behind the app. The window was made
    ''' with routeClosesIt, so a cancelled one waits for this close rather than
    ''' closing itself on a ceiling first.</para>
    ''' <para><b>A genuine failure: the plain close, exactly as before</b>, then
    ''' the dialog that follows, BEFORE the shell is shown (see
    ''' <see cref="CloseConnectingWindowOntoTheShell"/>'s remarks, #545).</para>
    ''' <para>Every exit of this sub closes the window: a window made with
    ''' routeClosesIt has no ceiling of its own after a cancel.</para>
    ''' </remarks>
    Private Sub CloseStartupConnectingWindow(endedByOperator As Boolean, why As String)
        If Radios.ConnectingCancelClose.StartupSuccessor(endedByOperator) = Radios.StartupCloseSuccessor.TheShell Then
            Dim form = _connectingForm
            Try
                CloseConnectingWindowOntoTheShell(why & ", cancelled by the operator")
            Catch ex As Exception
                Tracing.TraceLine($"CloseStartupConnectingWindow ({why}): closing onto the shell failed, closing plainly: {ex.Message}", TraceLevel.Error)
                form?.CloseForm()
                _connectingForm = Nothing
                _connectAttempt = Nothing
            End Try
            Return
        End If
        _connectingForm?.CloseForm()
        _connectingForm = Nothing
        _connectAttempt = Nothing
    End Sub

    Private Sub wpfRadioFoundHandler(sender As Object, e As FlexBase.RigData)
        Tracing.TraceLine("wpfRadioFoundHandler:" & e.Serial &
            " occupancy stations=" & e.GuiClientStations.Count, TraceLevel.Info)
        ' Both homes, not one verdict. IsRemote is now derived from these two
        ' flags plus the operator's path choice, so a radio that is on the LAN
        ' and registered with SmartLink no longer has its remote identity
        ' thrown away by whichever announcement arrived last.
        Dim item As New JJFlexWpf.Dialogs.RadioListItem() With {
            .Serial = e.Serial,
            .Name = e.Name,
            .ModelName = e.ModelName,
            .LanAvailable = e.LanAvailable,
            .WanAvailable = e.WanAvailable,
            .GuiClientStations = e.GuiClientStations,
            .OccupancyKnown = True,
            .RigData = e
        }
        _wpfRadioFoundCallback?.Invoke(item)
    End Sub

    Private _wpfRadioRemovedCallback As Action(Of String, String)

    Private Sub wpfRadioRemovedHandler(sender As Object, serial As String, name As String)
        _wpfRadioRemovedCallback?.Invoke(serial, name)
    End Sub

    ''' <summary>
    ''' Session-scoped SmartLink account override, set by "Use Now" in the
    ''' account manager and by picking a row that belongs to another account.
    ''' ShowAccountSelector and <see cref="ResolveSmartLinkAccount"/> honor it
    ''' AHEAD of the saved default. Empty = no override.
    '''
    ''' <para><b>The session is the CONNECTION, not the process (#342).</b>
    ''' This was written in three places and cleared in none, so borrowing an
    ''' account for one radio quietly became a mode that outlived it. On
    ''' 2026-08-28 Noel connected to Don's 6300, disconnected, connected locally
    ''' to his own 8600, and was told the 8600 is not registered under Don's
    ''' address — every word of that true, and the answer to a question nobody
    ''' asked. <see cref="CloseTheRadio"/> now clears it, and every transition
    ''' is traced: nothing announced the state that was silently steering the
    ''' account resolver, which is why it survived from 2026-08-05 to
    ''' 2026-08-28.</para>
    ''' </summary>
    Private SessionSmartLinkEmail As String = ""

    ''' <summary>
    ''' The SmartLink account setupRemote would actually use, resolved the same
    ''' way ShowAccountSelector resolves it: a lone saved account wins outright,
    ''' then the session "Use Now" override, then the saved default. Nothing
    ''' resolves when several accounts exist and none has been chosen — that is
    ''' the case where the account picker appears, and pretending otherwise
    ''' would let the selector name an account the connect never uses.
    ''' Re-read on every call so the account manager's changes are visible
    ''' while the selector is still open.
    ''' </summary>
    Friend Function ResolveSmartLinkAccount() As Radios.SmartLinkAccount
        Dim slAccounts = Radios.FlexBase.SharedAccountManager.Accounts
        If slAccounts.Count = 0 Then Return Nothing
        If slAccounts.Count = 1 Then Return slAccounts(0)

        If Not String.IsNullOrEmpty(SessionSmartLinkEmail) Then
            Dim sessAcct = slAccounts.FirstOrDefault(Function(a) a.Email.Equals(SessionSmartLinkEmail, StringComparison.OrdinalIgnoreCase))
            If sessAcct IsNot Nothing Then
                ' Say so. This is the one line that makes the override visible:
                ' it is the hinge every SmartLink question in the app turns on
                ' (FlexBase.ResolveCurrentAccountHook points here), and until
                ' #342 it steered the registration advisory, the radio list and
                ' the account button without ever appearing in a trace. Traced
                ' only when the override actually WINS, so an ordinary run
                ' carries no extra noise.
                Tracing.TraceLine($"ResolveSmartLinkAccount: session override '{sessAcct.Email}' is steering this resolve, ahead of the saved default", TraceLevel.Info)
                Return sessAcct
            End If
        End If

        Dim opName = PersonalData.UniqueOpName(CurrentOp)
        Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
        If Not String.IsNullOrEmpty(cfg.SmartLinkAccountEmail) Then
            Return slAccounts.FirstOrDefault(Function(a) a.Email.Equals(cfg.SmartLinkAccountEmail, StringComparison.OrdinalIgnoreCase))
        End If
        Return Nothing
    End Function

    ''' <summary>
    ''' Saved-account count plus the account in play, for the radio selector's
    ''' account button, its accessible name, and the readable account line.
    ''' </summary>
    Friend Function ResolveSmartLinkAccountState() As JJFlexWpf.Dialogs.SmartLinkAccountState
        Dim acct = ResolveSmartLinkAccount()
        Return New JJFlexWpf.Dialogs.SmartLinkAccountState() With {
            .Count = Radios.FlexBase.SharedAccountManager.Accounts.Count,
            .Email = If(acct?.Email, ""),
            .FriendlyName = If(acct?.FriendlyName, "")
        }
    End Function

    Private Sub wpfSelectorProc(initialCall As Boolean)
        NewRigControl("radio picker")

        ' Wire account selector to auto-use most recent saved account.
        ' If credentials are expired, setupRemote falls through to PerformNewLogin
        ' automatically. New accounts can be added via SmartLink Account Manager menu.
        RigControl.ShowAccountSelector = Function(mgr)
                                             Dim accounts = mgr.Accounts
                                             Tracing.TraceLine($"ShowAccountSelector: {accounts.Count} saved account(s)", TraceLevel.Info)
                                             If accounts.Count = 0 Then
                                                 Tracing.TraceLine("ShowAccountSelector: no accounts, triggering new login", TraceLevel.Info)
                                                 Return (True, Nothing, True) ' trigger new login
                                             End If
                                             ' If only one account, auto-select it
                                             If accounts.Count = 1 Then
                                                 Dim only = accounts(0)
                                                 Tracing.TraceLine($"ShowAccountSelector: single account '{only.FriendlyName}' ({only.Email}), auto-selected", TraceLevel.Info)
                                                 Return (False, only, True)
                                             End If
                                             ' Session override ("Use Now") outranks the saved default. Never
                                             ' persisted — module state only, gone at app exit.
                                             If Not String.IsNullOrEmpty(SessionSmartLinkEmail) Then
                                                 Dim sessAcct = accounts.FirstOrDefault(Function(a) a.Email.Equals(SessionSmartLinkEmail, StringComparison.OrdinalIgnoreCase))
                                                 If sessAcct IsNot Nothing Then
                                                     Tracing.TraceLine($"ShowAccountSelector: using session-override account '{sessAcct.FriendlyName}' ({sessAcct.Email})", TraceLevel.Info)
                                                     Return (False, sessAcct, True)
                                                 End If
                                             End If
                                             ' Multiple accounts — try to use the saved default from auto-connect config
                                             Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                             Dim savedConfig = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                             If Not String.IsNullOrEmpty(savedConfig.SmartLinkAccountEmail) Then
                                                 Dim defaultAcct = accounts.FirstOrDefault(Function(a) a.Email.Equals(savedConfig.SmartLinkAccountEmail, StringComparison.OrdinalIgnoreCase))
                                                 If defaultAcct IsNot Nothing Then
                                                     Tracing.TraceLine($"ShowAccountSelector: using default account '{defaultAcct.FriendlyName}' ({defaultAcct.Email}) from auto-connect config", TraceLevel.Info)
                                                     Return (False, defaultAcct, True)
                                                 End If
                                             End If
                                             ' No default found — show picker dialog on UI thread
                                             Dim selectedAccount As Radios.SmartLinkAccount = Nothing
                                             Dim newLogin As Boolean = False
                                             Dim cancelled As Boolean = False
                                             Dim useOnce As Boolean = False
                                             WpfMainWindow.Dispatcher.Invoke(
                                                 Sub()
                                                     Dim acctCallbacks As New JJFlexWpf.Dialogs.SmartLinkAccountCallbacks() With {
                                                         .GetAccounts = Function() mgr.Accounts.
                                                             OrderBy(Function(a) a.FriendlyName, StringComparer.CurrentCultureIgnoreCase).
                                                             Select(Function(a) New JJFlexWpf.Dialogs.SmartLinkAccountInfo() With {
                                                                 .FriendlyName = a.FriendlyName,
                                                                 .Email = a.Email,
                                                                 .LastUsed = a.LastUsed,
                                                                 .AccountData = a,
                                                                 .AutoStartRemote = a.AutoStartRemote,
                                                                 .ConnectionTier = a.ConnectionMode,
                                                                 .TierChosen = a.TierChosen
                                                             }).ToList(),
                                                         .RenameAccount = Function(oldName, newName) mgr.RenameAccount(oldName, newName),
                                                         .DeleteAccount = Sub(name) mgr.DeleteAccount(name),
                                                         .SetAutoStartRemote = Sub(name, enabled)
                                                                                   Dim acct = mgr.Accounts.FirstOrDefault(Function(a) a.FriendlyName.Equals(name, StringComparison.OrdinalIgnoreCase))
                                                                                   If acct IsNot Nothing Then
                                                                                       acct.AutoStartRemote = enabled
                                                                                       mgr.SaveAccounts()
                                                                                   End If
                                                                               End Sub,
                                                         .ScreenReaderSpeak = Sub(msg, interrupt) Radios.ScreenReaderOutput.Speak(msg, interrupt),
                                                         .SetConnectionTier = Function(email, tier) mgr.ChooseConnectionMode(email, tier)
                                                     }
                                                     Dim dlg As New JJFlexWpf.Dialogs.SmartLinkAccountDialog(acctCallbacks)
                                                     Dim result = dlg.ShowDialog()
                                                     If result <> True Then
                                                         cancelled = True
                                                     ElseIf dlg.NewLoginRequested Then
                                                         newLogin = True
                                                     Else
                                                         selectedAccount = TryCast(dlg.SelectedAccountData, Radios.SmartLinkAccount)
                                                         useOnce = dlg.UseOnceRequested
                                                     End If
                                                 End Sub)
                                             If cancelled Then
                                                 Tracing.TraceLine("ShowAccountSelector: user cancelled", TraceLevel.Info)
                                                 Return (False, Nothing, False)
                                             End If
                                             If newLogin Then
                                                 Tracing.TraceLine("ShowAccountSelector: user requested new login", TraceLevel.Info)
                                                 Return (True, Nothing, True)
                                             End If
                                             If selectedAccount IsNot Nothing Then
                                                 If useOnce Then
                                                     ' Session only; the saved default stays as-is.
                                                     SessionSmartLinkEmail = selectedAccount.Email
                                                     Tracing.TraceLine($"ShowAccountSelector: use-now '{selectedAccount.FriendlyName}' ({selectedAccount.Email}), default unchanged", TraceLevel.Info)
                                                 Else
                                                     ' The button says "Set Default" — make that true from this
                                                     ' picker too, so next time no picker is needed at all.
                                                     savedConfig.SmartLinkAccountEmail = selectedAccount.Email
                                                     savedConfig.Save(BaseConfigDir, opName)
                                                     Tracing.TraceLine($"ShowAccountSelector: user selected '{selectedAccount.FriendlyName}' ({selectedAccount.Email}), saved as default", TraceLevel.Info)
                                                 End If
                                             End If
                                             Return (False, selectedAccount, True)
                                         End Function

        ' Load auto-connect config for this operator
        Dim operatorName = PersonalData.UniqueOpName(CurrentOp)
        Dim autoConfig = Radios.AutoConnectConfig.Load(BaseConfigDir, operatorName)

        ' Remote-first startup: resolve the account setupRemote WOULD use,
        ' mirroring ShowAccountSelector's order (single account → session
        ' override → saved default), and honor its AutoStartRemote flag.
        ' Ambiguous cases (multiple accounts, nothing resolved) would show
        ' the account picker anyway, so they never auto-start.
        Dim resolvedAcct As Radios.SmartLinkAccount = ResolveSmartLinkAccount()
        Dim autoStartRemote As Boolean = resolvedAcct IsNot Nothing AndAlso resolvedAcct.AutoStartRemote
        If autoStartRemote Then
            Tracing.TraceLine($"wpfSelectorProc: remote-first startup for account '{resolvedAcct.FriendlyName}' ({resolvedAcct.Email})", TraceLevel.Info)
        End If

        ' Guards against starting local discovery twice.
        '
        ' RigControl.LocalRadios() calls apiInit(True), which DISPOSES and
        ' re-creates the radio API. Calling it a second time while discovery is
        ' already running tears the live session down underneath itself: the
        ' trace shows "apiInit:True" followed immediately by "Discovery.Receive:
        ' task exited cleanly", and a connect made afterwards reached TCP and
        ' then never finished Start - 56 seconds to a timeout. Found 2026-08-18,
        ' the same day discovery was moved ahead of the picker and quietly
        ' acquired a second caller.
        Dim localDiscoveryRunning As Boolean = False

        ' Build the callbacks for the WPF dialog
        ' Declared BEFORE the callbacks that capture it, assigned once the
        ' picker exists, so a callback the picker invokes can name the picker
        ' as the owner of whatever it puts up - see ShowConnecting below.
        Dim dialog As JJFlexWpf.Dialogs.RigSelectorDialog = Nothing

        Dim callbacks As New JJFlexWpf.Dialogs.RigSelectorCallbacks() With {
            .StartLocalDiscovery = Sub()
                                       If localDiscoveryRunning Then
                                           Tracing.TraceLine(
                                               "StartLocalDiscovery: already running, not re-initialising",
                                               TraceLevel.Info)
                                           Return
                                       End If
                                       RigControl.LocalRadios()
                                       localDiscoveryRunning = True
                                   End Sub,
            .ReplayDiscoveredRadios = Sub() RigControl.ReplayDiscoveredRadios(),
            .StartRemoteDiscovery = Sub(onComplete As Action(Of Radios.RemotePassOutcome))
                                        ' Run on background thread — WebView2 auth can take seconds
                                        Dim t As New Thread(
                                            Sub()
                                                RigControl.RemoteRadios()
                                                ' Notify completion immediately. Session-level success:
                                                ' IsConnected is RADIO-level and is still False after a
                                                ' successful radio-LIST pass, so it can't carry this flag.
                                                ' The outcome, not a Boolean: a sign-in the operator
                                                ' cancelled is not "unreachable" (#1244).
                                                Dim outcome = RigControl.RemotePassOutcome
                                                Tracing.TraceLine($"StartRemoteDiscovery: calling onComplete ({outcome})", TraceLevel.Info)
                                                onComplete?.Invoke(outcome)
                                                Tracing.TraceLine("StartRemoteDiscovery: onComplete returned", TraceLevel.Info)
                                            End Sub)
                                        t.IsBackground = True
                                        t.SetApartmentState(ApartmentState.STA)
                                        t.Name = "SmartLink"
                                        t.Start()
                                    End Sub,
            .RegisterRadioFound = Sub(callback)
                                      _wpfRadioFoundCallback = callback
                                      AddHandler FlexBase.RadioFound, AddressOf wpfRadioFoundHandler
                                  End Sub,
            .UnregisterRadioFound = Sub()
                                        RemoveHandler FlexBase.RadioFound, AddressOf wpfRadioFoundHandler
                                        _wpfRadioFoundCallback = Nothing
                                    End Sub,
            .RegisterRadioRemoved = Sub(callback)
                                        _wpfRadioRemovedCallback = callback
                                        AddHandler FlexBase.RadioRemoved, AddressOf wpfRadioRemovedHandler
                                    End Sub,
            .UnregisterRadioRemoved = Sub()
                                          RemoveHandler FlexBase.RadioRemoved, AddressOf wpfRadioRemovedHandler
                                          _wpfRadioRemovedCallback = Nothing
                                      End Sub,
            .StartRemoteRefresh = Sub(onComplete As Action(Of Radios.RemotePassOutcome))
                                      ' Same shape as StartRemoteDiscovery, but cycles the
                                      ' SmartLink session first so the server sends a fresh
                                      ' radio list (it sends one per TLS session, ever).
                                      Dim t As New Thread(
                                          Sub()
                                              RigControl.RefreshRemoteRadios()
                                              Dim outcome = RigControl.RemotePassOutcome
                                              Tracing.TraceLine($"StartRemoteRefresh: calling onComplete ({outcome})", TraceLevel.Info)
                                              onComplete?.Invoke(outcome)
                                              Tracing.TraceLine("StartRemoteRefresh: onComplete returned", TraceLevel.Info)
                                          End Sub)
                                      t.IsBackground = True
                                      t.SetApartmentState(ApartmentState.STA)
                                      t.Name = "SmartLink"
                                      t.Start()
                                  End Sub,
            .SaveAutoConnectSettings = Sub(serial, radioName, isRemote, lowBW, enabled)
                                           Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                           Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                           If enabled Then
                                               cfg.SetAutoConnectRadio(serial, radioName, isRemote,
                                                   RigControl.CurrentSmartLinkEmail, lowBW)
                                           Else
                                               If cfg.RadioSerial = serial Then
                                                   cfg.ClearAutoConnectRadio()
                                               End If
                                           End If
                                           cfg.Save(BaseConfigDir, opName)
                                       End Sub,
            .SaveGlobalAutoConnect = Sub(enabled)
                                         Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                         Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                         cfg.GlobalAutoConnectEnabled = enabled
                                         cfg.Save(BaseConfigDir, opName)
                                     End Sub,
            .CheckOtherAutoConnect = Function(serial)
                                         Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                         Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                         Return (cfg.HasDifferentAutoConnectRadio(serial), cfg.RadioName)
                                     End Function,
            .ScreenReaderSpeak = Sub(msg, interrupt)
                                     Radios.ScreenReaderOutput.Speak(msg, interrupt)
                                 End Sub,
            .AutoConnectSerial = If(autoConfig.RadioSerial, ""),
            .AutoConnectDesired = autoConfig.Enabled,
            .AutoConnectLowBW = autoConfig.LowBandwidth,
            .IsInitialBringup = initialCall,
            .GlobalAutoConnectEnabled = autoConfig.GlobalAutoConnectEnabled,
            .CurrentSmartLinkEmail = RigControl.CurrentSmartLinkEmail,
            .OpenParms = OpenParms,
            .ShowConnecting = Function(msg, voice)
                                  ' A SmartLink account pass — not a radio
                                  ' connect. The picker composes both the
                                  ' sentence and the heartbeat, because it is
                                  ' the only thing that knows which operation
                                  ' this is and which account it is for (task
                                  ' #294). This used to hand over a bare message
                                  ' and let the window guess its own subject by
                                  ' scraping it.
                                  '
                                  ' OWNED BY THE PICKER (Sprint 45 Track A2). Track A
                                  ' left this one unowned, so when the pass finished
                                  ' the foreground went wherever Windows put it
                                  ' rather than back to the picker that asked. The
                                  ' picker is the window this callback belongs to,
                                  ' and this reads its handle at the moment it asks
                                  ' - always after it has been constructed and shown,
                                  ' because only a live picker can press Refresh.
                                  Dim pickerHandle = IntPtr.Zero
                                  If dialog IsNot Nothing Then
                                      Try
                                          pickerHandle = New System.Windows.Interop.WindowInteropHelper(dialog).Handle
                                      Catch
                                      End Try
                                  End If
                                  Dim frm = New ConnectingForm(msg, voice, pickerHandle)
                                  frm.Show()
                                  Return Sub() frm.CloseForm()
                              End Function,
            .ShowSmartLinkAccountManager = Sub() WpfMainWindow.ShowSmartLinkAccountManager(),
            .ShowSmartLinkAccountManagerOwnedBy = Sub(owner) WpfMainWindow.ShowSmartLinkAccountManager(owner),
            .AutoStartRemote = autoStartRemote,
            .GetRadioAvailability = Function(serial)
                                        ' The SmartLink answer carries the list behind it, so the
                                        ' picker can tell online from last seen (#619).
                                        Dim wanSighting As FlexBase.RigData = Nothing
                                        Dim avail = RigControl.RadioAvailability(serial, wanSighting)
                                        Return (avail.lan, avail.wan, wanSighting)
                                    End Function,
            .GetSmartLinkAccountState = Function() ResolveSmartLinkAccountState(),
            .GetCurrentRig = Function() RigControl,
            .SetSessionAccount = Sub(email)
                                     SessionSmartLinkEmail = If(email, "")
                                     Tracing.TraceLine($"RigSelector.SetSessionAccount: session override = '{SessionSmartLinkEmail}'", TraceLevel.Info)
                                 End Sub,
            .EngageSmartLinkPresence = Sub()
                                           ' #382. The picker decides WHETHER (its roster is
                                           ' the condition); this only performs it. Routed
                                           ' through the rig because presence engagement wires
                                           ' that instance's radio-list intake as well as the
                                           ' sessions - a session nobody is listening to would
                                           ' hold a connection open and still leave every row
                                           ' a guess.
                                           If RigControl Is Nothing Then
                                               Tracing.TraceLine("EngageSmartLinkPresence: no rig yet, presence not engaged", TraceLevel.Warning)
                                               Return
                                           End If
                                           RigControl.EngageSmartLinkPresence()
                                       End Sub
        }

        ' Wire the save-default delegate so ShowSmartLinkAccountManager can persist the selection
        WpfMainWindow.SaveDefaultSmartLinkAccount = Sub(email)
                                                         Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                                         Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                                         cfg.SmartLinkAccountEmail = email
                                                         cfg.Save(BaseConfigDir, opName)
                                                         Tracing.TraceLine($"SaveDefaultSmartLinkAccount: saved {email} to auto-connect config", TraceLevel.Info)
                                                     End Sub
        WpfMainWindow.GetDefaultSmartLinkEmail = Function() As String
                                                     Dim opName = PersonalData.UniqueOpName(CurrentOp)
                                                     Dim cfg = Radios.AutoConnectConfig.Load(BaseConfigDir, opName)
                                                     Return If(cfg.SmartLinkAccountEmail, "")
                                                 End Function

        ' Let discovery settle BEFORE the picker exists.
        '
        ' Opening the picker immediately meant the operator met a list that was
        ' still assembling itself. A sighted user never notices that - rows
        ' appear and they glance once at the end - but every update is an event
        ' a screen reader may voice, so the churn IS the experience through
        ' speech. On 2026-08-18 it came out as "no radios online" followed a
        ' second later by "1 radio online": the dialog correcting itself aloud.
        '
        ' Rewording the churn only narrates it more precisely. Settling first
        ' removes it, because nothing changes after the operator arrives. The
        ' window holds for at most two seconds, ends early once radios have
        ' answered and gone quiet, and Escape skips it.
        ' ══ THE FRONT DOOR, AND THE RULE FOR ITS SEAMS ═══════════════════════
        '
        ' Three windows in a row - Searching for radios, Select Radio, and
        ' Connecting - and THE NEXT ONE IS UP BEFORE THE CURRENT ONE GOES.
        '
        ' Measured 2026-09-05 at 60 ms resolution (Sprint 45 Track A), watching
        ' every top-level window of the process and every foreground change
        ' through one connect: each window closed before the next opened, so
        ' for 155 ms and then 75 ms the process owned no visible window and
        ' Windows handed the foreground down the Z-order to File Explorer. The
        ' shell then appeared mid-connect and took the foreground from
        ' Connecting, which took it back 158 ms later. And when Connecting
        ' closed, GetForegroundWindow returned 0 for 74 ms. Nine foreground
        ' transitions in 4.1 seconds, three of them to nothing of ours.
        '
        ' A screen reader flushes its speech on EVERY one of those and reads
        ' the new window's title, so "Connecting" was destroyed twice, File
        ' Explorer got a word in twice, and the operator heard the main window
        ' announced twice. Sprint 44 cut what this stretch SAYS from 711
        ' characters to 159, and it could not help, because the windows
        ' underneath were destroying the speech regardless. This is not fixed
        ' with timing or shorter sentences; it is fixed with fewer and
        ' better-ordered window transitions:
        '
        '   * The settling window is shown and pumped WITHOUT closing itself.
        '     The picker is constructed and shown over it, and only once the
        '     picker has rendered and holds the foreground is the settling
        '     window closed behind it (WindowHandoff).
        '   * The Connecting window is raised from the picker's Closing event,
        '     while the picker is still on screen, so the foreground passes
        '     directly from one to the other.
        '   * The Connecting window is Win32-OWNED by the shell - created owned
        '     on the menu route, adopted on the launch route the moment the
        '     shell is shown (ShowConnectingFormOnOwnThread, openTheRadio) - so
        '     that when it closes, Windows hands activation to the shell rather
        '     than to nobody.
        '   * And the shell, when it becomes visible mid-connect, does so
        '     without taking the foreground (openTheRadio).
        Dim settling As JJFlexWpf.Dialogs.DiscoveringRadiosWindow = Nothing
        Try
            settling = New JJFlexWpf.Dialogs.DiscoveringRadiosWindow(PendingDisconnectLead)
            PendingDisconnectLead = Nothing

            ' THIS is where the wait actually is, and it is here on BOTH routes
            ' — launch, and Radio menu then Connect. Measured 2026-08-25:
            ' the window is constructed, StartLocalDiscovery blocks for about
            ' five and a half seconds, and only then does ShowDialog announce
            ' anything. The launch-time voice started in ApplicationEvents
            ' covers the run-up to here; this one covers the block itself and
            ' is the only cover the manual route gets, because on that route
            ' there is no launch to have started one.
            '
            ' ONLY when no voice is already running (#551). On the launch route
            ' the one started in ApplicationEvents is still going, and starting
            ' a second voice here superseded it - which meant speaking a fresh
            ' opening line about the same search. The 2026-09-05 transcript had
            ' both, 450 ms apart: "Starting up, looking for radios on your
            ' network." and then "Looking for radios on your network." The
            ' running voice's repeats cover this block just as well; a restart
            ' bought one more sentence and nothing else. The menu route has no
            ' launch voice, so there this Start is the only cover, as before.
            '
            ' Same words as the launch voice, from the same lexicon keys; the
            ' reasoning is on the call in ApplicationEvents.
            If Not Radios.ProgressVoice.Running Then
                Radios.ProgressVoice.Start(
                    "local discovery",
                    Radios.Lexicon.Get("connect.discovery.searching"),
                    Nothing,
                    Radios.Lexicon.Get("connect.discovery.still_searching"),
                    Nothing)
            End If

            ' Through the callback, NOT RigControl.LocalRadios() directly, so
            ' the picker's own start finds discovery already running.
            callbacks.StartLocalDiscovery.Invoke()

            ' Returns when discovery has settled or the operator skipped, WITH
            ' THE WINDOW STILL OPEN. It goes only once the picker is up.
            settling.ShowAndWaitForSettle()
        Catch ex As Exception
            ' Never let the waiting room stop the operator reaching the picker.
            Tracing.TraceLine("DiscoveringRadiosWindow failed: " & ex.Message, TraceLevel.Warning)
        End Try

        ' The picker, constructed while the settling window is still on screen.
        ' Its owner comes from JJFlexDialog.OwnerHandleProvider - the shell -
        ' and never from "whatever window of ours is visible", which right now
        ' would be the settling window; Windows destroys owned windows with
        ' their owner, so a picker owned by it would go down with it.
        dialog = New JJFlexWpf.Dialogs.RigSelectorDialog(callbacks)
        If settling IsNot Nothing Then
            JJFlexWpf.WindowHandoff.CloseAfterSuccessorShown(settling, dialog)
        End If

        ' The Connecting window, raised while the picker is STILL VISIBLE.
        '
        ' Stuck-modal escape (2026-05-04): it runs on its own message-pump
        ' thread so Escape and the X close button respond even while Start()
        ' blocks the main UI thread in its station-name-wait loop.
        '
        ' Task #93: the picker names the radio and the leg it is about to try
        ' one statement before it closes, into the exact window change that
        ' flushes a screen reader's queue. The same sentence arrives WITH this
        ' window instead, where it cannot be cut - the WHICH PATH half is what
        ' tells the operator whether to expect three seconds or thirty, and it
        ' was the half most reliably lost.
        '
        ' Idempotent, because it has two callers: the picker's Closing event
        ' (the normal path - the picker is still up, so the foreground goes
        ' straight from it to this window), and the line after ShowDialog
        ' returns (the fallback if Closing could not, which is the old order:
        ' a gap, but a connect).
        Dim connectingRaised As Boolean = False
        Dim raiseConnecting As Action =
            Sub()
                If connectingRaised Then Return
                connectingRaised = True

                ' Start profiling the manual connect path. The event keeps the
                ' name it has always had; it now fires at Closing, a few
                ' milliseconds before the window is actually gone.
                Radios.ConnectionProfiler.Current = New Radios.ConnectionProfiler()
                Radios.ConnectionProfiler.Current.RecordEvent("dialog_closed")

                ' Set CurrentRig from the dialog's selected radio data
                Dim rigData = TryCast(dialog.SelectedRigData, FlexBase.RigData)
                If rigData IsNot Nothing Then
                    CurrentRig = rigData
                End If

                Dim radioName = If(CurrentRig?.Name, "radio")
                ShowConnectingFormOnOwnThread(radioName, Radios.ConnectionProfiler.Current,
                                              dialog.SelectedConnectingLine)
                Radios.ConnectionProfiler.Current?.RecordEvent("connecting_form_shown")
            End Sub

        AddHandler dialog.Closing,
            Sub(s, e)
                ' The picker assigns DialogResult BEFORE it calls Close() on the
                ' connect path, so it is readable here. Cancel, Escape and the X
                ' leave it False or Nothing, and raise nothing.
                If dialog.DialogResult = True Then
                    Try
                        raiseConnecting()
                    Catch ex As Exception
                        connectingRaised = False
                        Tracing.TraceLine("wpfSelectorProc: raising Connecting from the picker's Closing failed, will raise after it: " & ex.Message, TraceLevel.Warning)
                    End Try
                End If
            End Sub

        Dim wpfResult As Boolean?
        Try
            wpfResult = dialog.ShowDialog()
        Finally
            ' The hand-off normally closed the settling window long ago. If the
            ' picker never rendered - it threw before showing - the settling
            ' window must not be left standing over a flow that has moved on.
            If settling IsNot Nothing AndAlso settling.IsLoaded Then
                Try
                    settling.Close()
                Catch
                End Try
            End If
        End Try

        If wpfResult = True Then
            radioSelected = DialogResult.OK

            ' Normally a no-op - the Closing handler above already did it while
            ' the picker was on screen. The fallback if it could not.
            raiseConnecting()

            ' For remote radios: use ReconnectRemote which establishes a fresh SmartLink
            ' session before connecting. The existing session from RemoteRadios() has a
            ' stale GUIClient lifecycle that causes client removal without re-add ~1.2s
            ' into Start(), triggering early abort. A fresh session doesn't have this issue.
            ' For local radios: just discover and connect directly — no SmartLink needed.
            Dim serial = dialog.SelectedSerial
            Dim lowBW = dialog.SelectedLowBW
            Dim isRemote = dialog.SelectedIsRemote
            Dim pathForced = dialog.SelectedPathForced
            Dim connectOk As Boolean = False

            ' The walk: the chosen path first, then the chain's remaining
            ' entries when the attempt fails — announcing every move, never
            ' silently. A forced path has no fallbacks by construction
            ' (force-remote is the hole-punch test instrument; succeeding
            ' over the wrong path would invalidate the test).
            '
            ' Held at module scope, not in a local, so it is still here when
            ' the OPEN fails long after this loop has returned — see
            ' _pendingWalk and ResumeWalkAfterFailedOpen (task #284).
            Dim walk = Radios.ConnectWalk.Build(
                serial, lowBW,
                If(isRemote, Radios.ConnectPathKind.SmartLink, Radios.ConnectPathKind.Local),
                dialog.SelectedFallbackPaths, pathForced)
            _pendingWalk = walk
            Radios.ConnectionHistory.DiscardPendingOutcome()

            ' The old line printed preferWanPath beside forced, which are two
            ' different questions in two vocabularies, and reading them as one
            ' cost a day: the trace said forced=False and forceWanPath=True one
            ' line apart and both were true (#284). Only ONE question belongs
            ' here — may this walk move on? — because which identity a leg
            ' resolves is now decided by the leg's own name, and the itinerary
            ' already prints that.
            Tracing.TraceLine($"wpfSelectorProc: connecting {serial} lowBW={lowBW} walk=[{walk.Describe()}] forced={pathForced} fallbackAllowed={walk.HasNextLeg}", TraceLevel.Info)
            Radios.ConnectionProfiler.Current?.RecordEvent("connect_call_begin")

            ' Auth ladder, rung 5: while another path remains in the chain, a
            ' SmartLink auth failure walks on instead of prompting. Only an
            ' exhausted chain earns the native sign-in form — tracked here so
            ' the retry-with-form below knows the failure was auth-shaped.
            Dim suppressedAuthFailure As Boolean = False

            Do
                connectOk = RunWalkLeg(walk, suppressedAuthFailure)
                If connectOk Then Exit Do
                ' A cancel is never walked on (the tiers work, Track B): the
                ' operator pressed Escape to get OUT, and until now only the
                ' walk resumed after a failed open honoured that. One rule,
                ' ConnectWalk.MayMoveOn, for both.
                If Not walk.MayMoveOn(WalkCancelled()) Then
                    If WalkCancelled() Then Tracing.TraceLine($"wpfSelectorProc: leg {walk.LegIndex} ({walk.Current}) ended by operator cancel; not walking on", TraceLevel.Info)
                    Exit Do
                End If
                AnnounceWalkOn(walk, "wpfSelectorProc")
                walk.MoveNext()
            Loop

            ' The chain is exhausted and a SmartLink leg failed on auth while
            ' its prompt was suppressed: NOW the native sign-in is earned.
            ' Never after a cancel.
            If Not connectOk AndAlso suppressedAuthFailure AndAlso Not WalkCancelled() Then
                Tracing.TraceLine("wpfSelectorProc: chain exhausted after suppressed auth failure — retrying SmartLink with sign-in allowed", TraceLevel.Info)
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.walk.signing_in"), VerbosityLevel.Critical, True)
                Dim retrySw = System.Diagnostics.Stopwatch.StartNew()
                connectOk = RigControl.ReconnectRemote(serial, lowBW, forceWanPath:=True, allowInteractiveLogin:=True)
                retrySw.Stop()
                If connectOk Then
                    ' Armed, not recorded — the open still has to happen.
                    Radios.ConnectionHistory.ArmPendingOutcome(serial,
                        Radios.ConnectPathKind.SmartLink.ToString(), retrySw.ElapsedMilliseconds,
                        pathForced)
                ElseIf Not OperatorCancelledThisConnect(RigControl) Then
                    ' A dial the operator cancelled is no failure (repair round 6).
                    Radios.ConnectionHistory.Record(serial, Radios.ConnectPathKind.SmartLink.ToString(),
                        If(RigControl.LastConnectFailureReport?.Class.ToString(), "failed"),
                        retrySw.ElapsedMilliseconds, pathForced)
                End If
            End If

            ' The one-time SmartLink tier offer (the tiers work, decisions 6
            ' and 7). Only here, at the walk's end, so every other permitted
            ' path has already failed; only when the SmartLink leg was refused
            ' because the account's tier forbids what the radio needs and that
            ' tier was never chosen. Yes saves the offered tier for every radio
            ' on the account and plans the SmartLink connect again under it.
            ' THE ATTEMPT WALK MUST KEEP THIS: whatever replaces the loop above
            ' asks RigControl.PendingTierOffer once the walk is exhausted (a
            ' cancel clears it instead), and re-plans on Yes. So must every
            ' other place a walk gives up: see OfferHigherSmartLinkTier.
            If Not connectOk Then
                connectOk = OfferTierAndReplanSmartLink(serial, lowBW, pathForced, "wpfSelectorProc")
            End If

            If Not connectOk Then
                _pendingWalk = Nothing
                Radios.ConnectionHistory.DiscardPendingOutcome()
                ' Onto the shell, shown first if need be (#545). On the launch
                ' route this close used to happen with the shell still hidden,
                ' so the foreground fell to whatever was behind us and the
                ' verdict below was spoken into the shell's later arrival.
                CloseConnectingWindowOntoTheShell("connect leg failed")
                ' QB Track D: speak the classified evidence, not a bare verdict.
                ' FlexBase files LastConnectFailureReport at every failure site
                ' (auth vs server vs radio-missing vs refused vs timed out),
                ' including the verbatim router rule when the evidence points
                ' at the router. Bare "Connection failed" only when the report
                ' is genuinely absent. Track C's pre-attempt refusal rides in as
                ' ConnectFailureClass.PreflightRefused via the same property.
                Dim advice = RigControl.LastConnectFailureAdvice
                Dim failMsg = If(String.IsNullOrEmpty(advice),
                                 Radios.Lexicon.Get("connect.walk.failed"),
                                 Radios.Lexicon.Get("connect.walk.failed_with_advice", ("advice", advice)))

                ' DO NOT SPEAK THE VERDICT HERE. Task #212: the connecting
                ' window has just been asked to close, and a screen reader
                ' flushes its queue when the focused window changes — so this
                ' sentence was being issued into the exact transition that
                ' destroys it, which is how a failed connect can sound like a
                ' hang. It is held instead and spoken by openTheRadio once the
                ' shell window is back in front, which is the same shape as
                ' PendingDisconnectLead: information belongs to the surface that
                ' has focus, not to the moment before it.
                '
                ' AND NOT AT ALL WHEN THE OPERATOR STOPPED IT. Pressing Escape
                ' or Alt+F4 already said "Connection attempt cancelled" at
                ' Critical, and a cancel arrives here indistinguishable from a
                ' failure because both simply leave connectOk false. Following
                ' the operator's own decision with "Connection failed" would tell
                ' them something went wrong when what actually happened is that
                ' they stopped it — and holding the verdict until the shell is in
                ' front is exactly what would make that reliably audible for the
                ' first time. A cancel has to sound like stopping.
                '
                ' THE SAME FOR A SIGN-IN THE OPERATOR CANCELLED (#1244): closing
                ' a SmartLink sign-in window already said "Login cancelled", and
                ' "Connection failed" after it would contradict them.
                If RigControl.CancelRequested Then
                    Tracing.TraceLine("wpfSelectorProc: connect ended by operator cancel — no failure verdict", TraceLevel.Info)
                ElseIf RigControl.SignInCancelledByOperator Then
                    Tracing.TraceLine("wpfSelectorProc: connect ended by the operator cancelling the SmartLink sign-in — no failure verdict", TraceLevel.Info)
                Else
                    PendingConnectVerdict = failMsg
                    Tracing.TraceLine("wpfSelectorProc: holding the connect verdict until the shell is back in front — " & failMsg, TraceLevel.Info)
                End If

                ' Sprint 30 Track D's failure-moment offer (#78), wired here
                ' rather than in MainWindow — the track's note named that file,
                ' but the chain walk lives here and this is the only place a
                ' NAMED radio's connect is finally known to have failed.
                '
                ' Auth failures are deliberately excluded, per DiagnosticOffer's
                ' own reasoning: signing in fixes them, and the diagnostic log
                ' carries the SmartLink email and JWT fragments, so exporting
                ' one costs privacy and buys no diagnosis. Everything else — a
                ' refusal, a timeout, a radio that was not there — is exactly
                ' the case where the log holds the whole handshake and the
                ' evidence goes stale fastest.
                '
                ' A CANCEL IS EXCLUDED FOR THE SAME REASON, and it was not
                ' before: an operator who pressed Escape got a Problems-list
                ' entry reading "The connection to K5NER failed" and heard the
                ' offer to send a diagnostic about it. Nothing failed. Two of the
                ' three attempts in the 2026-08-26 field trace ended this way, so
                ' this is the common case rather than a corner of one.
                Dim failClass = RigControl.LastConnectFailureReport?.Class
                If Not RigControl.CancelRequested AndAlso
                   Not RigControl.SignInCancelledByOperator AndAlso
                   (Not failClass.HasValue OrElse
                    failClass.Value <> Radios.ConnectFailureClass.AuthenticationFailed) Then
                    Dim failedName = RigControl.RadioNickname
                    If String.IsNullOrEmpty(failedName) Then failedName = serial
                    Radios.OperationFailure.Report(
                        Radios.FailureKind.ConnectFailed,
                        $"The connection to {failedName} failed",
                        "JJ Flexible Radio Access recorded the whole connection attempt. Sending that " &
                        "record is the fastest way to find out why.")
                End If

                radioSelected = DialogResult.Cancel
                RigControl.Dispose()
                RigControl = Nothing
                Return
            End If
            Radios.ConnectionProfiler.Current?.RecordEvent("connect_call_end", New Dictionary(Of String, Object) From {
                {"success", True}
            })
        Else
            _pendingWalk = Nothing
            Radios.ConnectionHistory.DiscardPendingOutcome()
            radioSelected = DialogResult.Cancel
            RigControl.Dispose()
            RigControl = Nothing
        End If
    End Sub

    ''' <summary>
    ''' The one-time offer to raise a SmartLink account's tier (the tiers work,
    ''' decisions 6 and 7). Asks only when <paramref name="rig"/>'s last
    ''' SmartLink dial earned an offer: refused because the tier forbids what
    ''' the radio needs, on an account whose tier was never chosen. Yes saves
    ''' the offered tier as chosen; No saves the account's CURRENT tier as
    ''' chosen (never lowering it) and the account is never asked again; Cancel or Escape decides nothing and saves
    ''' nothing. Writes only our own accounts file, never a radio.
    ''' Returns True only when Yes was answered and saved, so the caller plans
    ''' the connect again.
    '''
    ''' <para>Called at EVERY point where a connect's walk gives up (repair
    ''' round 1, Codex's B2): the selector's walk end, the walk resumed after a
    ''' failed open, the remote retry ladder, the auto-connect retry and the
    ''' startup Try Again. Asked at most once per connect
    ''' (<see cref="_tierOfferAskedThisConnect"/>); a pending offer that is not
    ''' asked, because the operator cancelled the connect or it was already
    ''' asked, is cleared with a trace line saying why. Cancel clears it too.</para>
    ''' </summary>
    Private Function OfferHigherSmartLinkTier(rig As FlexBase, where As String) As Boolean
        Dim offer = rig?.PendingTierOffer
        If offer Is Nothing Then Return False
        If rig.CancelRequested OrElse rig.SignInCancelledByOperator Then
            rig.DismissTierOffer($"{where}: the operator cancelled the {If(rig.CancelRequested, "connect", "SmartLink sign-in")}")
            Return False
        End If
        If _tierOfferAskedThisConnect Then
            rig.DismissTierOffer($"{where}: already asked once on this connect")
            Return False
        End If
        _tierOfferAskedThisConnect = True
        Tracing.TraceLine($"OfferHigherSmartLinkTier ({where}): offering tier {CInt(offer.OfferedTier) + 1} to {offer.AccountEmail} for {offer.Serial}", TraceLevel.Info)
        ' Yes, No and Cancel, so Escape closes it (Cancel); the default is
        ' Cancel, so a stray Enter decides nothing.
        '
        ' The attention claim, as ShowErrorCallback takes it (#331): this box
        ' can be raised while the connecting window is still up, TopMost and
        ' reclaiming the foreground five times a second, and without the
        ' claim the operator has a question they cannot reach.
        Dim answer As DialogResult
        Radios.WindowFocusForcer.PushAttentionWindow()
        Try
            answer = MessageBox.Show(AppShellForm, rig.TierOfferQuestion(offer),
                Radios.SmartLink.SmartLinkTierOffers.Title(),
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3)
        Finally
            Radios.WindowFocusForcer.PopAttentionWindow()
        End Try
        Select Case answer
            Case DialogResult.Yes
                Return rig.AnswerTierOffer(offer, True).HasValue
            Case DialogResult.No
                rig.AnswerTierOffer(offer, False)
                Return False
            Case Else
                rig.DismissTierOffer($"{where}: answered Cancel — nothing saved, the account may be offered on a later connect")
                Return False
        End Select
    End Function

    ''' <summary>
    ''' A walk has given up: put the pending tier offer, and on Yes plan the
    ''' SmartLink connect again under the newly saved tier, for the same radio
    ''' and through the same brokering lookup (sendRemoteConnect re-reads the
    ''' account from the shared manager). Returns True when the SmartLink
    ''' session came up; the open is the caller's. Shared by the selector's
    ''' walk end and the walk resumed after a failed open (repair round 1),
    ''' and the last walk end (repair round 2).
    ''' Only a Yes reaches the re-plan; No and Cancel dial nothing. The re-plan
    ''' first retires a session the failed open left up (repair round 3):
    ''' see FlexBase.ReplanSmartLinkUnderRaisedTier.
    ''' </summary>
    Private Function OfferTierAndReplanSmartLink(serial As String, lowBW As Boolean, pathForced As Boolean, where As String) As Boolean
        If Not OfferHigherSmartLinkTier(RigControl, where) Then Return False
        Tracing.TraceLine($"{where}: tier raised by the operator — planning the SmartLink connect again", TraceLevel.Info)
        Dim offerSw = System.Diagnostics.Stopwatch.StartNew()
        Dim ok = RigControl.ReplanSmartLinkUnderRaisedTier(serial, lowBW, pathForced, where)
        offerSw.Stop()
        If ok Then
            Radios.ConnectionHistory.ArmPendingOutcome(serial,
                Radios.ConnectPathKind.SmartLink.ToString(), offerSw.ElapsedMilliseconds,
                pathForced)
        ElseIf Not OperatorCancelledThisConnect(RigControl) Then
            ' A dial the operator cancelled is no failure (repair round 6).
            Radios.ConnectionHistory.Record(serial, Radios.ConnectPathKind.SmartLink.ToString(),
                If(RigControl.LastConnectFailureReport?.Class.ToString(), "failed"),
                offerSw.ElapsedMilliseconds, pathForced)
        End If
        Return ok
    End Function

    ''' <summary>
    ''' True when the operator cancelled this connect: the rig's own flag, or a
    ''' cancel its SmartLink leg saw at one of its waits (the tiers work, Track
    ''' B). The second is kept by the leg, so it survives the flag being cleared.
    ''' Or a SmartLink sign-in window the operator closed (#1244): "Login
    ''' cancelled" has been said, and the walk never goes on to another path.
    ''' </summary>
    Private Function WalkCancelled() As Boolean
        ' The attempt's own cancel first (repair round 4): it survives the rig.
        If ConnectAttemptCancelled() Then Return True
        Dim rig = RigControl
        Return rig IsNot Nothing AndAlso (rig.CancelRequested OrElse rig.SmartLinkLegCancelled OrElse rig.SignInCancelledByOperator)
    End Function

    ''' <summary>
    ''' Say that this leg failed and the walk is moving to the next one.
    ''' Returns False when there is no next one, so the caller stops.
    '''
    ''' <para>No silent path substitution: the fallback says so, out loud, in
    ''' the walk's own existing words. Both the selector's first pass and the
    ''' after-a-failed-open resume come through here, so a fallback sounds the
    ''' same whichever of them made it.</para>
    ''' </summary>
    Private Function AnnounceWalkOn(walk As Radios.ConnectWalk, where As String) As Boolean
        If walk Is Nothing OrElse Not walk.HasNextLeg Then Return False
        Tracing.TraceLine($"{where}: leg {walk.LegIndex} ({walk.DescribeWithMethod()}) failed; walking to {walk.PeekNext.Value}", TraceLevel.Info)
        ' One voice for every move of the walk, this one between paths and the
        ' SmartLink leg's own between methods: Radios.ConnectWalkAnnouncer, at
        ' Critical, interrupting, said once.
        Radios.ConnectWalkAnnouncer.SayMove(walk.Current, walk.PeekNext.Value)
        Return True
    End Function

    ''' <summary>
    ''' Attempt the walk's CURRENT leg on <see cref="RigControl"/>.
    '''
    ''' <para>Returns whether the SESSION connected — which is not the same
    ''' question as whether the radio opened, and conflating the two is task
    ''' #284. So a leg that connects does not write its history record yet; it
    ''' ARMS one, and whoever learns the open's fate commits it. A leg that
    ''' fails here failed at connect, which is knowable now, so it records
    ''' immediately.</para>
    '''
    ''' <para>One copy, two callers: the selector's first pass and
    ''' <see cref="ResumeWalkAfterFailedOpen"/>. A resumed leg must behave
    ''' identically to a first-pass one — including holding out for the WAN
    ''' identity on a SmartLink leg — and the only way to be sure of that is
    ''' for there to be one implementation.</para>
    ''' </summary>
    Private Function RunWalkLeg(walk As Radios.ConnectWalk, ByRef suppressedAuthFailure As Boolean) As Boolean
        Dim serial = walk.Serial
        Dim lowBW = walk.LowBW
        Dim legPath = walk.Current
        Dim legIndex = walk.LegIndex
        Dim lastLeg = walk.IsLastLeg
        Dim connectOk As Boolean = False
        Dim legSw = System.Diagnostics.Stopwatch.StartNew()

        If legPath = Radios.ConnectPathKind.SmartLink Then
            ' EVERY SmartLink leg resolves the WAN identity — first leg or
            ' fallback, forced or not. That is what makes it the SmartLink leg.
            ' It is not a compulsion and it says nothing about whether the
            ' operator forced anything; settling for the LAN object of a
            ' dual-homed radio here would make the announcement a lie (#85).
            ' Reading it as a compulsion is what produced a trace carrying
            ' forced=False and forceWanPath=True one line apart (#284).
            ' The forced PATH is recorded in the SmartLink connect record; it
            ' never changes the methods the tier allows (the tiers work).
            RigControl.SmartLinkPathForced = walk.Forced
            connectOk = RigControl.ReconnectRemote(serial, lowBW,
                forceWanPath:=True,
                allowInteractiveLogin:=lastLeg)
            ' The method the SmartLink leg attempted last (the forwarded ports,
            ' the radio's UPnP ports, a hole punch): the leg walks its methods
            ' itself, inside the radio layer, and the walk carries which one it
            ' reached.
            walk.NoteSmartLinkMethod(RigControl.SmartLinkLegMethod)
            Dim failReport = RigControl.LastConnectFailureReport
            If Not connectOk AndAlso Not lastLeg AndAlso failReport IsNot Nothing AndAlso
               failReport.Class = Radios.ConnectFailureClass.AuthenticationFailed Then
                suppressedAuthFailure = True
            End If
        Else
            ' A fallback local leg only makes sense when a LAN object
            ' actually exists — Connect() would otherwise resolve the
            ' WAN object and quietly travel SmartLink under a leg that
            ' announced itself as local.
            Dim avail = RigControl.RadioAvailability(serial)
            If legIndex > 0 AndAlso Not avail.lan Then
                legSw.Stop()
                Tracing.TraceLine($"connect walk: leg {legIndex} local skipped — radio not on the LAN", TraceLevel.Info)
                Radios.ConnectionHistory.Record(serial, legPath.ToString(), "not_found", legSw.ElapsedMilliseconds)
                Return False
            End If
            connectOk = RigControl.Connect(serial, lowBW)
        End If

        legSw.Stop()
        ' A forced leg is recorded and never taught from (task #287). Forcing
        ' SmartLink three times is how a hole punch gets tested from inside the
        ' shack; counting those as three preferences is how the instrument
        ' started reconfiguring the thing it was measuring.
        If connectOk Then
            Radios.ConnectionHistory.ArmPendingOutcome(serial, legPath.ToString(),
                legSw.ElapsedMilliseconds, walk.Forced)
        ElseIf OperatorCancelledThisConnect(RigControl) Then
            ' Escape while this leg's dial was under way (#1405, #1436, repair
            ' round 6): the dial's false is the operator's cancel, not a failure.
            Tracing.TraceLine($"connect walk: leg {legIndex} ({legPath}) cancelled by the operator while the dial was under way; not recorded", TraceLevel.Info)
        Else
            Radios.ConnectionHistory.Record(serial, legPath.ToString(),
                If(RigControl.LastConnectFailureReport?.Class.ToString(), "failed"),
                legSw.ElapsedMilliseconds, walk.Forced)
        End If
        Return connectOk
    End Function

    ''' <summary>
    ''' The open failed. Give the failure back to the walk instead of to the
    ''' operator: try the paths the itinerary still holds, opening each one
    ''' before calling it a success.
    '''
    ''' <para><b>Why this exists (task #284).</b> The walk used to end at the
    ''' session layer. SmartLink connected in 445 ms, the radio was found, a
    ''' remote connect was sent — and the loop exited on that success, fifty-six
    ''' seconds before the station-name wait gave up. The Local leg of
    ''' <c>[SmartLink, Local]</c> was never reached in either reproduction,
    ''' because nothing had failed yet at the moment the walk was still
    ''' running. A fallback that is never reached is not a fallback.</para>
    '''
    ''' <para><b>Why it can work at all.</b> It runs BEFORE any teardown. Both
    ''' traces show the order plainly: <c>rig's open failed</c>, then
    ''' <c>CloseTheRadio</c>, then <c>FlexBase.Dispose:True</c>, then
    ''' <c>Discovery.Receive: task exited cleanly</c> — the teardown FOLLOWS the
    ''' failure and is caused by it. At this point discovery is still up (the
    ''' 21:27 trace has the 8600 rediscovered at 192.168.50.100 forty
    ''' milliseconds after the failure), <c>myRadioList</c> still holds the LAN
    ''' object, and the FlexBase instance is intact — <c>Start()</c> disconnects
    ''' the FlexLib radio on timeout but disposes nothing. So the same instance
    ''' can connect the next leg, exactly as the first pass would have.</para>
    '''
    ''' <para>A cancel is not a failure and must not be walked on: the operator
    ''' pressed Escape because they wanted OUT, and offering them another
    ''' fifteen seconds of a different path is the opposite of answering.</para>
    ''' </summary>
    Private Function ResumeWalkAfterFailedOpen() As Boolean
        Dim walk = _pendingWalk
        If walk Is Nothing Then Return False
        If RigControl Is Nothing Then Return False

        If WalkCancelled() Then
            Tracing.TraceLine("connect walk: open failed after a cancel — not walking on", TraceLevel.Info)
            Return False
        End If

        Dim suppressedAuthFailure As Boolean = False
        Dim opened As Boolean = False

        If Not walk.HasNextLeg Then
            Tracing.TraceLine($"connect walk: open failed on {walk.Current} and the itinerary [{walk.Describe()}] is exhausted", TraceLevel.Info)
        Else
            opened = WalkOnAfterFailedOpen(walk, suppressedAuthFailure)
        End If

        ' The walk gives up HERE, not in wpfSelectorProc (repair round 1,
        ' Codex's B2): a SmartLink leg refused by its tier, before or after the
        ' failed open, left an offer nobody had put. The same once-per-connect
        ' offer; on Yes the SmartLink connect is planned again and opened.
        If Not opened Then
            If OfferTierAndReplanSmartLink(walk.Serial, walk.LowBW, walk.Forced, "connect walk (after failed open)") Then
                Dim tierRig = RigControl
                opened = RunConnectPhaseOffUiThread("TierOfferStart", Function() tierRig.Start())
                Radios.ConnectionHistory.CommitPendingOutcome(opened, OperatorCancelledThisConnect(tierRig))
                Tracing.TraceLine($"connect walk: SmartLink under the raised tier {If(opened, "opened", "did not open")}", If(opened, TraceLevel.Info, TraceLevel.Warning))
            End If
        End If

        Return opened
    End Function

    ''' <summary>
    ''' The legs of <see cref="ResumeWalkAfterFailedOpen"/> after the failed
    ''' one, in order, until one opens or the operator cancels. Split out
    ''' unchanged (repair round 1) so the resumed walk has one end, where the
    ''' tier offer is put.
    ''' </summary>
    Private Function WalkOnAfterFailedOpen(walk As Radios.ConnectWalk, ByRef suppressedAuthFailure As Boolean) As Boolean
        Dim opened As Boolean = False

        Do
            If Not walk.MayMoveOn(WalkCancelled()) Then Exit Do
            AnnounceWalkOn(walk, "connect walk (after failed open)")
            ' The path being left may still hold its session open: an open can
            ' fail with the command connection up. It is closed before the
            ' next path connects, our own goodbye and our own socket, so the
            ' radio never holds two sessions with this program's one client
            ' identity (the tiers work, Track B; Track A's repair 3 did the
            ' same for the tier offer's Yes).
            RigControl.RetireSessionBeforeNextLeg("connect walk (after failed open)")
            walk.MoveNext()
            Radios.ConnectionProfiler.Current?.RecordEvent("walk_resume_leg", New Dictionary(Of String, Object) From {
                {"leg", walk.LegIndex},
                {"path", walk.Current.ToString()}
            })

            If Not RunWalkLeg(walk, suppressedAuthFailure) Then Continue Do

            ' The session is up on this leg. It is not a success until the
            ' radio opens, which is the whole lesson of this task.
            Tracing.TraceLine($"connect walk: leg {walk.LegIndex} ({walk.Current}) connected — opening", TraceLevel.Info)
            ' Off the UI thread (#402), like every other Start in the connect
            ' phase. RunWalkLeg itself stays on the UI thread on purpose: its
            ' last leg may raise the interactive sign-in.
            Dim walkRig = RigControl
            opened = RunConnectPhaseOffUiThread("WalkStart", Function() walkRig.Start())
            Radios.ConnectionHistory.CommitPendingOutcome(opened, OperatorCancelledThisConnect(walkRig))
            If opened Then
                Tracing.TraceLine($"connect walk: leg {walk.LegIndex} ({walk.Current}) opened", TraceLevel.Info)
                Exit Do
            End If

            Tracing.TraceLine($"connect walk: leg {walk.LegIndex} ({walk.Current}) connected but did not open", TraceLevel.Warning)
            If WalkCancelled() Then Exit Do
        Loop

        Return opened
    End Function

    ''' <summary>
    ''' Open the radio — builds OpenParms, runs selector, wires MainWindow.
    ''' Moved from Form1 during Sprint 11 Phase 11.8.
    ''' </summary>
    Friend Function openTheRadio(initialCall As Boolean) As Boolean
        ' Reentry guard (#402): with the connect phase pumping messages on the
        ' UI thread, a second activation (menu double-fire, a hotkey mid-
        ' connect) could open a second picker over a live connect. One at a
        ' time; the ConnectingForm's cancel is the way to abandon the first.
        If _connectPhaseActive Then
            Tracing.TraceLine("openTheRadio: connect already in flight — reentry ignored", TraceLevel.Warning)
            Return False
        End If
        _connectPhaseActive = True
        Try
            Return openTheRadioCore(initialCall)
        Finally
            _connectPhaseActive = False
            ' Whatever way the open ended, its attempt has (repair round 4): a
            ' cancel never outlives it into a later connect.
            _connectAttempt = Nothing
        End Try
    End Function

    Private Function openTheRadioCore(initialCall As Boolean) As Boolean
        Try
            Dim rv As Boolean
            ' No itinerary until this attempt builds one. Auto-connect reaches
            ' the open without going through the selector, so a walk left over
            ' from an earlier attempt must not be inherited by it.
            _pendingWalk = Nothing
            Radios.ConnectionHistory.DiscardPendingOutcome()
            ' A new connect: the one-time tier offer may be put once on it.
            _tierOfferAskedThisConnect = False
            OpenParms = New FlexBase.OpenParms()
            OpenParms.ProgramName = ProgramName
            OpenParms.ParentWindow = AppShellForm
            ' The radio layer's way onto the UI thread, and the shell's own way
            ' to come forward, set beside the parent window so the SmartLink
            ' sign-in never has to cast that window to a WinForms control. Only
            ' this code knows what the shell is; a shell of another kind supplies
            ' its own invoker here.
            If AppShellForm IsNot Nothing Then
                Dim shell = AppShellForm
                OpenParms.UiThread = Radios.UiThreadInvoker.ForControl(shell)
                OpenParms.ActivateParentWindow = Sub()
                                                     shell.Activate()
                                                     shell.BringToFront()
                                                 End Sub
            End If
            OpenParms.CWTextReceiver = AddressOf Commands.DisplayDecodedText
            OpenParms.FormatFreqForRadio = AddressOf UlongFreq
            OpenParms.FormatFreq = AddressOf FormatFreqUlong
            OpenParms.GotoHome = AddressOf WpfMainWindow.gotoHome
            OpenParms.ConfigDirectory = BaseConfigDir & "\Radios"
            OpenParms.AudioDevicesFile = AudioDevicesFile
            OpenParms.GetOperatorName = AddressOf currentOperatorName
            ' No callsign, no transmit (#335): the radio layer asks for the
            ' OPERATOR's callsign at every key, never the radio's own field.
            OpenParms.GetOperatorCallsign = AddressOf currentOperatorCallsign
            ' The transmit rules (the TX band lockout and the 60 m rules, #1310,
            ' #1161, #1307): the radio layer asks the application's one judge.
            OpenParms.JudgeTransmitHere = AddressOf judgeTransmitHere
            OpenParms.OperatorLicense = AddressOf operatorLicenseForHolds
            OpenParms.StationName = StationName
            OpenParms.BrailleCells = CurrentOp.BrailleDisplaySize
            OpenParms.License = CurrentOp.License
            OpenParms.Profiles = CurrentOp.Profiles
            ' Sprint 32 Track H: the Profiles dialog can now add and update
            ' entries in that list, and the Radios layer has no idea where the
            ' operator's record is stored. This is how such a change survives
            ' the session — and it is also why deleting a profile stopped coming
            ' back on the next launch.
            OpenParms.SaveOperator = AddressOf Operators.UpdateCurrentOp

            ' Check for auto-connect on initial startup
            If initialCall Then
                Dim autoConnectResult = TryAutoConnectOnStartup()
                If autoConnectResult = AutoConnectStartupResult.Connected Then
                    rv = True
                    radioSelected = DialogResult.OK
                    AppShellForm?.Activate()
                    GoTo RadioConnected
                ElseIf autoConnectResult = AutoConnectStartupResult.UserCancelled Then
                    rv = False
                    radioSelected = DialogResult.Cancel
                    Return rv
                End If
            End If

            ' Run WPF RigSelector on T1 (main UI thread) directly.
            wpfSelectorProc(initialCall)

            ' Bring the shell forward ONLY when the connecting window is already
            ' gone - a cancelled or failed connect. On a successful one it is
            ' still up, holding the foreground and owned by the shell, and
            ' Activate() here took the foreground from it on the menu route
            ' (where the shell is visible) for Connecting's reclaim timer to
            ' take back: one more pair of window announcements in the middle
            ' of the connect narration. The shell gets the foreground when
            ' Connecting closes, by ownership, without asking (Sprint 45 Track A).
            If _connectingForm Is Nothing Then AppShellForm?.Activate()

            ' The connecting window is gone and the shell is in front again, so
            ' this is the first moment a verdict on a failed connect can survive
            ' being said. Critical and interrupting: a connect that did not
            ' happen is a state change the operator has to hear at any
            ' verbosity, and by now nothing else is mid-sentence.
            If Not String.IsNullOrEmpty(PendingConnectVerdict) Then
                Dim verdict = PendingConnectVerdict
                PendingConnectVerdict = Nothing
                Radios.ScreenReaderOutput.Speak(verdict, VerbosityLevel.Critical, True)
            End If

            rv = (radioSelected = DialogResult.OK)

RadioConnected:
            If rv Then
                Radios.ConnectionProfiler.Current?.RecordEvent("wiring_begin")
                WpfMainWindow.RigControl = RigControl
                WpfMainWindow.OpenParms = OpenParms
                WpfMainWindow.CloseRadioCallback = AddressOf CloseTheRadio
                ' #331. Wired BEFORE Start() is called, and _radioPowerOn goes
                ' true inside Start() — so an SSL or SmartLink drop during the
                ' connect raises this box while ConnectingForm is still up,
                ' TopMost, and re-activating itself five times a second. The
                ' connecting form is not closed until after Start() and all its
                ' retries. The attention claim is what stands that timer down
                ' and drops its TopMost for the duration; without it a blind
                ' operator has a modal they cannot reach in front of an
                ' application they cannot use.
                WpfMainWindow.ShowErrorCallback = Sub(msg, title)
                                                      Radios.WindowFocusForcer.PushAttentionWindow()
                                                      Try
                                                          MessageBox.Show(AppShellForm, msg, title, MessageBoxButtons.OK, MessageBoxIcon.Error)
                                                      Finally
                                                          Radios.WindowFocusForcer.PopAttentionWindow()
                                                      End Try
                                                  End Sub
                ' The daily-trace call that used to sit here is gone. Nothing in
                ' the app ever set KeepDailyTraceLogs, and the always-on log with
                ' per-session archiving IS the daily-trace idea done properly —
                ' see docs/planning/active/diagnostic-log-surface.md §8.3.
                WpfMainWindow.PowerOnCallback = Sub()
                                                    SetupKnob()
                                                End Sub
                ' Compared first: a title write can make the screen reader speak
                ' the window (#550), and the poll sends the same line every tick.
                WpfMainWindow.UpdateTitleBar = Sub(title)
                                                   If AppShellForm IsNot Nothing AndAlso AppShellForm.Text <> title Then
                                                       AppShellForm.Text = title
                                                   End If
                                               End Sub
                ' Nothing on the way out: an exit closes the radio too, and a
                ' window about to close has no reason to announce a new title.
                WpfMainWindow.NoRadioTitleSource = Function() If(Ending, Nothing, NoRadioWindowTitle())
                WpfMainWindow.WireRadioEvents()

                ' Ensure ShellForm is visible before Start() so error dialogs
                ' have a parent window and screen readers can announce them.
                '
                ' WITHOUT TAKING THE FOREGROUND. This was Show() then Activate(),
                ' and the 2026-09-05 trace shows what that did: the shell
                ' appeared mid-connect, took the foreground from Connecting at
                ' once, and Connecting's reclaim timer took it back 158 ms later
                ' - two transitions, one "JJ Flexible window" the operator did
                ' not ask for, and the connect narration flushed under it. The
                ' shell becomes visible here by design; it must not grab.
                If AppShellForm IsNot Nothing AndAlso Not AppShellForm.Visible Then
                    AppShellForm.ShowWithoutActivating()
                    Radios.ConnectionProfiler.Current?.RecordEvent("shellform_shown")
                    Threading.Thread.Sleep(500) ' Let window settle before any error dialogs
                End If

                ' ConnectingForm is already up from wpfSelectorProc or TryAutoConnect,
                ' on its own thread (stuck-modal escape, 2026-05-04), which is why
                ' the managed Owner property cannot be used - WinForms refuses it
                ' across threads. The Win32 owner relationship has no such rule,
                ' and it is what decides where activation goes when the form
                ' closes: to a visible, enabled owner, or else to whatever is next
                ' in the Z-order - which, with the hidden owner WinForms gives an
                ' unowned ShowInTaskbar=False form, was NOBODY: hwnd=0 for 74 ms
                ' in the 2026-09-05 trace. Owned by the shell, closing it hands
                ' the foreground straight to the shell. On the menu route the
                ' form was created owned; on the launch route the shell had no
                ' handle until the Show() just above, so it is adopted here.
                If AppShellForm IsNot Nothing Then
                    _connectingForm?.AdoptOwner(AppShellForm.NativeHandle)
                End If

                ' Create connection profiler if one doesn't already exist
                ' (wpfSelectorProc creates one for manual connect; auto-connect may not)
                If Radios.ConnectionProfiler.Current Is Nothing Then
                    Radios.ConnectionProfiler.Current = New Radios.ConnectionProfiler()
                End If

                Radios.ConnectionProfiler.Current?.RecordEvent("start_call_begin")
                Tracing.TraceLine("OpenTheRadio:rig is starting", TraceLevel.Info)
                ' Capture the instance: an error dialog inside Start() pumps messages,
                ' and a user cancel can run CloseTheRadio (nulling RigControl) before
                ' Start() returns — reading the global here lost the failure reason.
                Dim startingRig = RigControl
                ' Off the UI thread (#402): Start() can sit in its 45-second
                ' station-name wait, and on the UI thread that was a total
                ' lockout — no speech, no keys, no way to cancel.
                ' Start clears the rig's own cancel flag, so an Escape that
                ' landed before it (after an auto-connect came up) is the
                ' attempt's, asked here (repair round 4).
                If ConnectAttemptCancelled() Then
                    Tracing.TraceLine("OpenTheRadio: the operator cancelled before Start; not started", TraceLevel.Info)
                    rv = False
                Else
                    rv = RunConnectPhaseOffUiThread("Start", Function() startingRig.Start())
                End If
                Radios.ConnectionProfiler.Current?.RecordEvent("start_call_end", New Dictionary(Of String, Object) From {
                    {"success", rv},
                    {"failureReason", If(startingRig?.LastStartFailureReason, "")}
                })

                ' ══ THE OPEN HAS RESOLVED ═══════════════════════════════════
                '
                ' ONLY NOW is the leg's outcome actually known. Recording it at
                ' the moment the session connected is what taught the path
                ' policy that four failed SmartLink attempts were four
                ' successes (#284).
                '
                ' Committed BEFORE the walk resumes, because a resumed leg arms
                ' and commits a record of its own and this one must be closed
                ' first.
                ' A cancelled open is no failure (#1405, #1436, repair round 6;
                ' Codex's re-check of round 5): Escape while Start waited for
                ' its station or its proof ended it as cancelled, and globals
                ' wrote open_failed. The answer is asked here, after Start.
                Radios.ConnectionHistory.CommitPendingOutcome(rv, OperatorCancelledThisConnect(startingRig))

                ' ══ SOMEWHERE ELSE, THEN AGAIN HERE ═════════════════════════
                '
                ' Two mechanisms exist for a failed open, and the ORDER between
                ' them is the whole of task #288:
                '
                '   * ConnectWalk answers "try SOMEWHERE ELSE" — it holds the
                '     ordered itinerary and survives a failed open.
                '   * The retry ladder below answers "try AGAIN, HERE" — a
                '     lightweight RetryConnect on the same path, for the
                '     documented GUIClient re-add race.
                '
                ' They are not duplicates; they answer different questions. But
                ' until this task they ran in the wrong order, and the reason
                ' nobody noticed is that the ladder could not see the truth:
                ' CurrentRig.Remote reads a row built by LOCAL DISCOVERY, so it
                ' was false for a radio genuinely connected over SmartLink, the
                ' ladder never engaged, and the trace said "no retry path
                ' available (local or no serial)" during a failure where a local
                ' path plainly existed. RigControl.RemoteRig (theRadio.IsWan) is
                ' the live connection's own answer and is now what the ladder
                ' asks.
                '
                ' Making that value correct is what forces the ordering
                ' decision. With the old order, a SmartLink open failure would
                ' now burn two more RetryConnect attempts — each of which can
                ' sit in the 45-second station-name wait — BEFORE anything tried
                ' the LAN the radio is sitting on. That is strictly worse than
                ' the wrong answer it replaces, and it is exactly the #284
                ' failure shape.
                '
                ' So: prefer a different path over repeating the one that just
                ' failed. The walk goes first. It costs a genuinely remote
                ' operator almost nothing — a fallback local leg is skipped on a
                ' single availability check when the radio is not on the LAN — and
                ' it saves the shack case a minute and a half of doomed remote
                ' retries.
                '
                ' The ladder is NOT retired into the walk. ConnectWalk removes
                ' duplicate legs by construction, precisely so it never retries
                ' the path that just failed; folding a same-path retry in would
                ' fight its design. It keeps its own job and runs when the
                ' itinerary has nowhere left to go.
                If Not rv Then
                    rv = ResumeWalkAfterFailedOpen()
                End If
                _pendingWalk = Nothing

                ' If Start() failed because SmartLink connection was too slow or dropped
                ' during the guiClient re-add cycle, retry with a fresh connection.
                ' A fresh connection bypasses the slow re-add and usually succeeds quickly.
                ' Sprint 15.5: Two retry paths — remote manual and auto-connect.
                ' Stuck-modal escape: if the user pressed Escape / X, skip the retry path
                ' entirely. The cancel was deliberate; retrying would defeat the purpose.
                If Not rv AndAlso RigControl IsNot Nothing AndAlso
                   Not RigControl.IsConnected AndAlso
                   Not RigControl.CancelRequested AndAlso
                   Not RigControl.SignInCancelledByOperator AndAlso
                   Not ConnectAttemptCancelled() Then

                    Dim retrySerial = RigControl.ConnectedSerial
                    ' The LIVE connection's own answer, not the picker row's.
                    ' See the block comment above (#288).
                    Dim isRemote = RigControl.RemoteRig

                    If Not String.IsNullOrEmpty(retrySerial) AndAlso isRemote Then
                        ' Remote retry: lightweight reconnect using existing WAN session.
                        ' No re-auth, no WebView2, no new FlexBase. Up to 3 attempts total.
                        Dim maxAttempts = 3
                        For attempt = 2 To maxAttempts
                            ' Escape during an earlier attempt ends the ladder
                            ' (#1436, repair round 3): the operator asked out.
                            If WalkCancelled() Then
                                Tracing.TraceLine($"OpenTheRadio:retry attempt {attempt} not made; the operator cancelled", TraceLevel.Info)
                                Exit For
                            End If
                            Tracing.TraceLine($"OpenTheRadio:retry attempt {attempt}/{maxAttempts} (serial={retrySerial})", TraceLevel.Info)
                            TraceSessionContext.AddKeyEvent($"as_retry_attempt_{attempt}_remote")

                            Dim retryLegSw = System.Diagnostics.Stopwatch.StartNew()
                            ' Both halves of a retry leg block for seconds to
                            ' tens of seconds; neither belongs on the UI
                            ' thread (#402). The rig is captured per call the
                            ' same way startingRig is captured above.
                            Dim retryingRig = RigControl
                            If retryingRig IsNot Nothing AndAlso
                               RunConnectPhaseOffUiThread("RetryConnect", Function() retryingRig.RetryConnect()) Then
                                retryLegSw.Stop()
                                ' Armed, not recorded: this has not opened yet
                                ' either. Committed after the ladder, so a retry
                                ' that finally opens is written as the success it
                                ' is — with its OWN duration, not the first
                                ' attempt's — instead of leaving the ring saying
                                ' the connect failed when it did not.
                                Radios.ConnectionHistory.ArmPendingOutcome(retrySerial,
                                    Radios.ConnectPathKind.SmartLink.ToString(),
                                    retryLegSw.ElapsedMilliseconds)
                                Tracing.TraceLine($"OpenTheRadio:retry {attempt} - RetryConnect succeeded, calling Start", TraceLevel.Info)
                                rv = RunConnectPhaseOffUiThread("RetryStart", Function() retryingRig.Start())
                                If rv Then
                                    TraceSessionContext.AddKeyEvent($"as_retry_then_success_{attempt}_remote")
                                    TraceSessionContext.MarkOutcome(TraceSessionOutcome.AsRetryThenSuccess,
                                        $"Remote retry attempt {attempt} succeeded")
                                    Exit For
                                End If
                            Else
                                ' Deliberately NOT recorded. The ladder retries a
                                ' leg the ring has already accounted for, and
                                ' writing an entry per retry would turn one
                                ' operator-visible connect attempt into four in a
                                ' ten-entry store — crowding out the successes a
                                ' trend is made of. Only an attempt that OPENS
                                ' adds anything the ring did not already say.
                                Tracing.TraceLine($"OpenTheRadio:retry {attempt} - RetryConnect failed", TraceLevel.Error)
                            End If
                        Next

                        ' Repair round 1 (Codex's B2): a RetryConnect plans the
                        ' SmartLink connect afresh, so it can be refused by the
                        ' tier too. The ladder gives up here: the once-per-
                        ' connect offer, and on Yes one more retry under the
                        ' raised tier.
                        Dim tierRig = RigControl
                        If Not rv AndAlso tierRig IsNot Nothing AndAlso
                           OfferHigherSmartLinkTier(tierRig, "OpenTheRadio remote retry") Then
                            Dim tierSw = System.Diagnostics.Stopwatch.StartNew()
                            If RunConnectPhaseOffUiThread("TierOfferRetryConnect", Function() tierRig.RetryConnect()) Then
                                tierSw.Stop()
                                Radios.ConnectionHistory.ArmPendingOutcome(retrySerial,
                                    Radios.ConnectPathKind.SmartLink.ToString(),
                                    tierSw.ElapsedMilliseconds)
                                rv = RunConnectPhaseOffUiThread("TierOfferRetryStart", Function() tierRig.Start())
                            End If
                            Tracing.TraceLine($"OpenTheRadio: retry under the raised tier {If(rv, "opened", "did not open")}", If(rv, TraceLevel.Info, TraceLevel.Error))
                        End If

                        If Not rv AndAlso WalkCancelled() Then
                            ' Quiet, as the auto-connect retry below is: the
                            ' Connecting window has said the attempt was
                            ' cancelled (#1436, repair round 3).
                            Tracing.TraceLine("OpenTheRadio:remote retry ended by the operator cancelling — no failure verdict", TraceLevel.Info)
                        ElseIf Not rv Then
                            Tracing.TraceLine("OpenTheRadio:all retry attempts failed", TraceLevel.Error)
                            TraceSessionContext.MarkOutcome(TraceSessionOutcome.AsRetryFailed,
                                $"All {maxAttempts} remote retry attempts exhausted")
                            ' QB Track D: name the reason the app already knows.
                            ' Start()-stage failures carry LastStartFailureReason
                            ' (populated since 2026-08-05); connect-stage retries
                            ' carry LastConnectFailureAdvice. Say whichever we have.
                            Dim retryReason = RigControl?.LastConnectFailureAdvice
                            If String.IsNullOrEmpty(retryReason) Then
                                Dim startReason = RigControl?.LastStartFailureReason
                                If Not String.IsNullOrEmpty(startReason) Then retryReason = startReason & "."
                            End If
                            Dim retryMsg = If(String.IsNullOrEmpty(retryReason),
                                Radios.Lexicon.Get("connect.walk.retry_failed"),
                                Radios.Lexicon.Get("connect.walk.retry_failed_with_reason", ("retryReason", retryReason)))
                            Radios.ScreenReaderOutput.Speak(retryMsg, VerbosityLevel.Critical)
                        End If

                    ElseIf _autoConnectConfig IsNot Nothing AndAlso _autoConnectConfig.ShouldAutoConnect Then
                        ' Auto-connect retry — uses TryAutoConnect with saved config
                        Tracing.TraceLine("OpenTheRadio:Start failed with auto-connect config, retrying via TryAutoConnect", TraceLevel.Info)
                        TraceSessionContext.AddKeyEvent("as_retry_attempt_autoconnect")

                        Threading.Thread.Sleep(2000)
                        ' Escape during the pause (repair round 4, Codex's
                        ' blocker) cancelled the attempt on the old rig; it is
                        ' asked here, before a new rig is built, and the retry
                        ' is not made. Quiet below, as any cancel is.
                        Dim cancelledInThePause = WalkCancelled()
                        If cancelledInThePause Then
                            Tracing.TraceLine("OpenTheRadio:auto-connect retry not made; the operator cancelled during the pause before it", TraceLevel.Info)
                        End If

                        ' Nothing should be armed by now — the commit above
                        ' closed the first attempt's leg — but this FlexBase and
                        ' its whole connection are about to be thrown away, so
                        ' anything still pending belongs to a leg that
                        ' demonstrably did not open. Say so rather than let the
                        ' retry's own arm silently replace it (#286).
                        If Radios.ConnectionHistory.HasPendingOutcome Then
                            Radios.ConnectionHistory.CommitPendingOutcome(False, OperatorCancelledThisConnect(RigControl))
                        End If

                        ' Repair round 1 (Codex's B2): the auto-connect retry
                        ' is a walk of its own. When it gives up on a tier
                        ' refusal the once-per-connect offer is put, and a Yes
                        ' runs the retry once more under the raised tier.
                        Dim autoTierRaised As Boolean
                        Do
                            ' Asked again at each pass, before the new rig is built.
                            If cancelledInThePause OrElse ConnectAttemptCancelled() Then Exit Do
                            WpfMainWindow?.UnwireRadioEvents()
                            If autoTierRaised Then Tracing.TraceLine("OpenTheRadio: auto-connect retry again under the raised tier", TraceLevel.Info)
                            NewRigControl("auto-connect retry")
                            WpfMainWindow.RigControl = RigControl

                            ' Captured, and both blocking halves run off the UI
                            ' thread (#402); the WPF wiring between them stays on
                            ' the UI thread where it belongs.
                            Dim autoRetryRig = RigControl
                            ' An Escape while the rig was built: the attempt's, carried to it.
                            If ConnectAttemptCancelled() Then
                                autoRetryRig.RequestCancel()
                                Exit Do
                            End If
                            If RunConnectPhaseOffUiThread("AutoConnectRetry", Function() autoRetryRig.TryAutoConnect(_autoConnectConfig)) Then
                                WpfMainWindow.WireRadioEvents()
                                Tracing.TraceLine("OpenTheRadio:retry - rig is starting", TraceLevel.Info)
                                rv = RunConnectPhaseOffUiThread("AutoRetryStart", Function() autoRetryRig.Start())
                                If rv Then
                                    TraceSessionContext.AddKeyEvent("as_retry_then_success_autoconnect")
                                    TraceSessionContext.MarkOutcome(TraceSessionOutcome.AsRetryThenSuccess,
                                        "Auto-connect retry succeeded")
                                End If
                            End If
                            autoTierRaised = Not rv AndAlso OfferHigherSmartLinkTier(autoRetryRig, "OpenTheRadio auto-connect retry")
                        Loop While autoTierRaised

                        If Not rv AndAlso WalkCancelled() Then
                            ' The retry's SmartLink sign-in was cancelled by the
                            ' operator (#1244): "Login cancelled" has been said,
                            ' and "Connection failed" would contradict it. And
                            ' Escape on Connecting during the retry (#1436,
                            ' repair round 3, Codex's note): the window has said
                            ' the attempt was cancelled, so this is quiet too,
                            ' as the startup pass and Try Again are.
                            Tracing.TraceLine("OpenTheRadio:auto-connect retry ended by the operator cancelling (the connect or the SmartLink sign-in) — no failure verdict", TraceLevel.Info)
                        ElseIf Not rv Then
                            Tracing.TraceLine("OpenTheRadio:retry also failed", TraceLevel.Error)
                            TraceSessionContext.MarkOutcome(TraceSessionOutcome.AsRetryFailed,
                                "Auto-connect retry attempt exhausted")
                            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.walk.failed"), VerbosityLevel.Critical)
                        End If
                    Else
                        ' No ladder applies: a local connection has nothing to
                        ' re-establish over, and no serial means nothing to
                        ' re-establish TO. The walk has already had its turn
                        ' above, so arriving here means every path was tried.
                        Tracing.TraceLine($"OpenTheRadio:Start failed, no same-path retry available (remote={isRemote} serial='{retrySerial}')", TraceLevel.Info)
                    End If
                End If

                ' Repair round 2 (Codex's re-check): the last walk end. Startup
                ' auto-connect leaves no walk for ResumeWalkAfterFailedOpen, and
                ' the ladders above run only once the transport has fallen, so a
                ' SmartLink leg refused by its tier, followed by a Local leg
                ' whose session came up and whose open then failed with the
                ' command connection still up, reached the sweep below with its
                ' offer unshown. Put it here, whatever the transport's state and
                ' whether or not a walk ran: once per connect, a cancel still
                ' dismissed, and nothing at all when no offer is pending.
                If Not rv AndAlso RigControl IsNot Nothing Then
                    Dim giveUpRig = RigControl
                    rv = Radios.SmartLink.TierOfferAtGiveUp.RecoverAfterFailedOpen(
                        giveUpRig.PendingTierOffer, giveUpRig.CancelRequested OrElse giveUpRig.SignInCancelledByOperator, giveUpRig.IsConnected,
                        Function(offer) OfferTierAndReplanSmartLink(offer.Serial, giveUpRig.ConnectedLowBW,
                            giveUpRig.SmartLinkPathForced, "OpenTheRadio (failed open, before giving up)"),
                        Function() RunConnectPhaseOffUiThread("TierOfferGiveUpStart", Function() giveUpRig.Start()),
                        Sub(opened) Radios.ConnectionHistory.CommitPendingOutcome(opened, OperatorCancelledThisConnect(giveUpRig)),
                        Sub(why) giveUpRig.DismissTierOffer(why))
                End If

                ' Whatever the ladder armed — a RetryConnect that came up, or an
                ' auto-connect retry's leg — resolves here. A no-op when nothing
                ' is armed, which is the ordinary case. A cancelled retry's open
                ' (AutoRetryStart, RetryStart) is no failure either (repair round 6).
                Radios.ConnectionHistory.CommitPendingOutcome(rv, OperatorCancelledThisConnect(RigControl))

                If Not rv Then
                    radioSelected = DialogResult.Abort
                End If
            End If

            ' Repair rounds 1 and 2: every walk end above, the last one included,
            ' has put or cleared a tier offer on a failed open. One still
            ' pending here was earned by a SmartLink leg the connect then left
            ' by another path, and the radio opened that way. Say so, and drop
            ' it. (On a failed open this is a no-op since repair round 2; the
            ' reason is kept for a rig the last walk end did not see.)
            RigControl?.DismissTierOffer(If(rv,
                "the radio opened over another path",
                "the connect ended with an offer the last walk end did not see"))

            ' Close the connecting window - onto the shell, which the form
            ' hands the foreground to as it goes (#545).
            CloseConnectingWindowOntoTheShell(If(rv, "open succeeded", "open failed"))

            If rv Then
                WpfMainWindow.OnRadioStarted()
            Else
                Tracing.TraceLine("OpenTheRadio:rig's open failed", TraceLevel.Error)
                If radioSelected = DialogResult.Abort Then
                    CloseTheRadio()
                ElseIf radioSelected = DialogResult.No Then
                    MessageBox.Show(AppShellForm, notConnected, ErrorHdr, MessageBoxButtons.OK)
                Else
#If LeaveBootTraceOn = 0 Then
                    turnTracingOff()
#End If
                End If
            End If
            Return rv
        Catch ex As Exception
            Tracing.TraceLine("openTheRadio exception:" & ex.Message & Environment.NewLine & ex.StackTrace, TraceLevel.Error)
            ' Tag the active trace session with the exception so the manifest
            ' entry reflects this was a crash, not a clean exit. Per Sprint 29
            ' Track A Phase 2 / memory/project_trace_persistence_design.md.
            TraceSessionContext.MarkOutcome(TraceSessionOutcome.Crashed,
                $"openTheRadio exception: {ex.GetType().Name}: {ex.Message}")
            TraceSessionContext.AddKeyEvent("opentheradio_exception")
            ' The radio object this open made is nobody's now: dispose it here,
            ' through the one owner, instead of leaving it live and
            ' presence-engaged until the next picker opens (#392). If the main
            ' window had already been wired to it, its events come off first,
            ' as CloseTheRadio does, while the radio object is still whole.
            Try
                If RigControl IsNot Nothing AndAlso WpfMainWindow IsNot Nothing _
                   AndAlso WpfMainWindow.RigControl Is RigControl Then
                    WpfMainWindow.UnwireRadioEvents()
                End If
            Catch unwireEx As Exception
                Tracing.TraceLine("openTheRadio exception: unwiring threw: " & unwireEx.Message, TraceLevel.Error)
            End Try
            ' A Connecting window still up is closed here too (#1453, repair 2):
            ' after a won cancel a startup window waits for its route's own
            ' close with no ceiling, and an exception here is that close's last
            ' chance. Onto the shell, as the open's normal tail closes it, and
            ' plainly if that fails, so every exit of this open closes it.
            If _connectingForm IsNot Nothing Then
                Dim stranded = _connectingForm
                Try
                    CloseConnectingWindowOntoTheShell("open threw")
                Catch closeEx As Exception
                    Tracing.TraceLine("openTheRadio exception: closing the Connecting window onto the shell failed, closing plainly: " & closeEx.Message, TraceLevel.Error)
                    stranded?.CloseForm()
                    _connectingForm = Nothing
                    _connectAttempt = Nothing
                End Try
            End If
            ReleaseRigControl("openTheRadio exception")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' THE one place a new radio object becomes RigControl (#392). Whatever
    ''' radio object was there is disposed first, here, so "the previous one
    ''' was disposed" is a property of the assignment and not of every caller
    ''' remembering to do it. A caller that has already disposed it loses
    ''' nothing: Dispose does its teardown once.
    ''' </summary>
    ''' <remarks>
    ''' Disposed BEFORE the new object is assigned, as every call site did by
    ''' hand: the old object's events still reach this module's handlers while
    ''' it tears down, exactly as before.
    ''' </remarks>
    Private Function NewRigControl(why As String) As FlexBase
        ReleaseRigControl(why)
        RigControl = New FlexBase(OpenParms)
        ' The rig asks its connect attempt too (#1405, #1436, repair round 5):
        ' Start clears the rig's own cancel flag, and the startup walk dials
        ' from a discovery wait, so an Escape on the Connecting window must
        ' reach both through the attempt, which outlives every rig it builds.
        RigControl.AttemptCancelledByOperator = AddressOf ConnectAttemptCancelled
        ' And its commit is the attempt's to agree to (repair round 8): the
        ' window's Escape and the open's commit are one race, so the window
        ' learns which won before it says anything.
        RigControl.AttemptCommitsOpen = AddressOf ConnectAttemptCommits
        Return RigControl
    End Function

    ''' <summary>
    ''' The radio object stops being ours (#392): disposed, and no longer named
    ''' by this module or by the main window. A dispose that throws is traced
    ''' and contained; the reference is dropped either way.
    ''' </summary>
    Private Sub ReleaseRigControl(why As String)
        Dim old = RigControl
        If old Is Nothing Then Return
        Try
            old.Dispose()
        Catch ex As Exception
            Tracing.TraceLine("ReleaseRigControl(" & why & "): dispose threw: " & ex.Message, TraceLevel.Error)
        End Try
        ' As CloseTheRadio does (#897): an open Check your audio stops reaching it.
        JJFlexWpf.Dialogs.CheckYourAudioDialog.NotifyRigDeparting(old)
        ' And an open Audio Workshop, the same way.
        JJFlexWpf.Dialogs.AudioWorkshopDialog.NotifyRigDeparting(old)
        RigControl = Nothing
        If WpfMainWindow IsNot Nothing AndAlso WpfMainWindow.RigControl Is old Then
            WpfMainWindow.RigControl = Nothing
        End If
    End Sub

    ''' <summary>
    ''' Close the radio and unwire all events.
    ''' Moved from Form1 during Sprint 11 Phase 11.8.
    ''' </summary>
    Friend Sub CloseTheRadio()
        Tracing.TraceLine("CloseTheRadio", TraceLevel.Info)
        ' A running scan ends with its radio (#1364, repair round 1).
        If scanstate <> scans.none Then scan.StopScan()

        WpfMainWindow?.UnwireRadioEvents()
        WpfMainWindow?.ShowNoRadioTitle()

        StopKnob()
        If SMeter IsNot Nothing Then
            SMeter.Peak = False
        End If
        If RigControl IsNot Nothing Then
            RigControl.Dispose()
            ' An open Check your audio stops reaching the disposed radio (#897):
            ' its radio controls go unavailable and its poll stops. Nothing it
            ' is finishing is ended here.
            JJFlexWpf.Dialogs.CheckYourAudioDialog.NotifyRigDeparting(RigControl)
            ' And an open Audio Workshop, the same way: a bench take still
            ' running there finishes as before.
            JJFlexWpf.Dialogs.AudioWorkshopDialog.NotifyRigDeparting(RigControl)
            RigControl = Nothing
            If WpfMainWindow IsNot Nothing Then
                WpfMainWindow.RigControl = Nothing
            End If
        End If

        ' Tear down the WAN SmartLink session that FlexBase opened against the
        ' user's account. Sprint 26 Phase 4 moved session ownership to the
        ' Coordinator and removed teardown from FlexBase.Dispose, which left the
        ' WAN session alive across user-initiated radio disconnects. The next
        ' setupRemote then reuses the existing session, sends ReRegister to an
        ' already-registered SmartLink server, and gets back the protocol-level
        ' "error| Invalid state for application registration" frame that the
        ' dispatcher silently drops — followed by a 10s wait for a radio_list
        ' that never arrives, the tri-state retry hitting the same dead end,
        ' and the user seeing "no radios" for ~27s after Disconnect-then-Remote.
        ' See traces 190104 / 190405 on 2026-05-11. Reconnecting the WAN
        ' session on the next Remote click costs ~200 ms, well below the cost
        ' of the timeout cascade it replaces.
        Try
            Dim activeSession = Radios.SmartLink.SmartLinkServices.Coordinator.ActiveSession
            If activeSession IsNot Nothing Then
                Tracing.TraceLine($"CloseTheRadio: disconnecting WAN session {activeSession.SessionId}", TraceLevel.Info)
                Radios.SmartLink.SmartLinkServices.Coordinator.DisconnectSession(activeSession.SessionId)
            End If
        Catch ex As Exception
            Tracing.TraceLine($"CloseTheRadio: WAN session teardown threw: {ex.Message}", TraceLevel.Warning)
        End Try

        ' The borrowed account goes back when the connection it was borrowed for
        ' ends (#342).
        '
        ' SessionSmartLinkEmail had three writers and no reader ever cleared it,
        ' so "use Don's account to reach Don's radio" became "use Don's account
        ' for the rest of this process". The next LOCAL connect — to the
        ' operator's OWN radio, on his own network — then had its SmartLink
        ' registration checked against Don's account, got a truthful "no", and
        ' offered to settle a question about a radio that had never been asked
        ' about under its owner's account. That offer writes a permanent
        ' per-radio answer, so the cost of the wrong question was never just a
        ' confusing dialog.
        '
        ' This is the single teardown point: Radio ▸ Disconnect calls it through
        ' CloseRadioCallback, SelectRadio calls it before reopening the picker,
        ' the failed-open path calls it on Abort, and ExitApplication calls it
        ' last. Clearing here means the picker always reopens resolving to the
        ' operator's own default, and a foreign row sets the override again the
        ' moment it is chosen — which is what an override is supposed to mean.
        '
        ' Traced unconditionally, including the boring case: a state that steers
        ' account resolution and never appears in a capture is exactly how this
        ' hid for three weeks.
        Tracing.TraceLine(
            If(String.IsNullOrEmpty(SessionSmartLinkEmail),
               "CloseTheRadio: no session SmartLink account override was in effect",
               $"CloseTheRadio: clearing session SmartLink account override '{SessionSmartLinkEmail}' — it belonged to the connection that just ended"),
            TraceLevel.Info)
        SessionSmartLinkEmail = ""
    End Sub

    ''' <summary>
    ''' Select a different radio — disconnect current, open new.
    ''' Moved from Form1.SelectRigMenuItem_Click during Sprint 11 Phase 11.8.
    ''' </summary>
    Friend Sub SelectRadio()
        Tracing.TraceLine("SelectRadio", TraceLevel.Info)
        Try
            ' Sprint 30 Track A: the lead is only earned by a radio that was
            ' actually CONNECTED. This used to hand the arriving picker
            ' "Disconnected from radio" for a radio the operator had never
            ' reached. Harmless-looking, and a lie the operator hears in the
            ' first sentence of the window they just opened. Newly likely rather
            ' than newly possible: Connect is now the first button on the rescue
            ' page, so the never-connected path is the ORDINARY one instead of a
            ' corner of the Radio menu.
            '
            ' THE REASON WRITTEN HERE UNTIL 2026-08-29 WAS WRONG, and it had
            ' been quoted into a task by then. It said "a cancelled picker
            ' leaves a live-but-unstarted FlexBase behind (only the Abort path
            ' closes it)". Only the parenthesis is true: CloseTheRadio does not
            ' run on a cancel. But wpfSelectorProc disposes the rig and nulls
            ' RigControl itself on every non-exception cancel — it has since
            ' Sprint 11 — so no live object is left, and the trace of 2026-08-29
            ' 08:48 shows FlexBase.Dispose immediately before "rig's open
            ' failed" on exactly that path. "CloseTheRadio did not run" is not
            ' the same claim as "the object survived"; reading one as the other
            ' is what put a false premise into task #386.
            '
            ' The guard is still right. What actually reaches it non-Nothing and
            ' unconnected is a rig that survived an EXCEPTION thrown during the
            ' picker, which openTheRadio's outer Catch swallows.
            '
            ' CloseTheRadio still runs either way - the stale object has to be
            ' disposed before openTheRadio builds another one.
            If RigControl IsNot Nothing AndAlso RigControl.IsConnected Then
                Dim radioName = RigControl.RadioNickname

                ' Do NOT speak here. Anything said at this moment is destroyed
                ' by the picker opening a beat later - a screen reader flushes
                ' on window change, and it makes no difference whether the
                ' utterance was queued or interrupting. Both were tried on
                ' 2026-08-18; the operator heard the new window's title and
                ' nothing else.
                '
                ' The disconnect is instead handed to the window that ARRIVES,
                ' which announces it as part of its own title. Information has
                ' to belong to the surface that has focus, not to the moment
                ' before it.
                PendingDisconnectLead = If(String.IsNullOrEmpty(radioName),
                                           "Disconnected from radio",
                                           "Disconnected from " & radioName)
                ' Our announcement above covers this disconnect, so keep the
                ' radio layer quiet rather than having both speak and race. Its
                ' own message is for UNEXPECTED drops, where nothing else is
                ' explaining what happened.
                Try
                    RigControl.SuppressSpeech = True
                Catch
                End Try
            End If

            If RigControl IsNot Nothing Then
                CloseTheRadio()
            End If
            openTheRadio(False)

            ' Sprint 31 Track R - the lead is a PREFERENCE for an arriving
            ' window, not a dependency on one.
            '
            ' As written, the lead only ever reached the operator if
            ' DiscoveringRadiosWindow was actually constructed. Several paths
            ' skip it: openTheRadio returns early when auto-connect is
            ' cancelled, its outer Catch returns False on any exception before
            ' the picker, and wpfSelectorProc wraps the waiting room in its own
            ' Try that deliberately swallows a failure so nothing can stop the
            ' operator reaching the picker. On any of those the message was set
            ' and silently dropped - and worse, SuppressSpeech had already muted
            ' the radio layer's own message, so the result was total silence
            ' where there used to be at least something.
            '
            ' Speaking it here cannot double up: the consumer clears the field
            ' the instant it takes it, so a non-Nothing value at this point
            ' means nothing carried it. Critical, because a disconnect is a
            ' state change the operator has to hear at any verbosity.
            If Not String.IsNullOrEmpty(PendingDisconnectLead) Then
                Dim stranded = PendingDisconnectLead
                PendingDisconnectLead = Nothing
                Tracing.TraceLine(
                    "SelectRadio: no window carried the disconnect lead, speaking it directly",
                    TraceLevel.Info)
                Radios.ScreenReaderOutput.Speak(stranded, VerbosityLevel.Critical, True)
            End If
        Catch ex As Exception
            Tracing.TraceLine("SelectRadio:exception " & ex.Message, TraceLevel.Error)
        End Try
    End Sub

    ''' <summary>
    ''' Show past Connection Test results. Sprint 15.5.
    ''' </summary>
    Friend Sub ShowTestResults()
        Tracing.TraceLine("ShowTestResults", TraceLevel.Info)
        Try
            Dim dates = Radios.ConnectionTestReport.GetAvailableDates()
            If dates.Count = 0 Then
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tester.results_none"))
                Return
            End If

            ' Generate report for the most recent date
            Dim latestDate = dates(0)
            Dim report = Radios.ConnectionTestReport.GenerateFromProfiles(latestDate)
            Dim reportPath = Radios.ConnectionTestReport.SaveReport(report, latestDate & "_analysis")

            If reportPath IsNot Nothing Then
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tester.results_saved",
                                                                    ("latestDate", latestDate), ("reportPath", reportPath)))
                ' Open the file in the default text editor; not on an isolated
                ' run, which must not open a window on the real desktop (#1255).
                Radios.ProfileReporter.OpenExport(reportPath)
            Else
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tester.results_save_failed"), VerbosityLevel.Critical)
            End If
        Catch ex As Exception
            Tracing.TraceLine("ShowTestResults:exception " & ex.Message, TraceLevel.Error)
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.tester.results_load_failed"), VerbosityLevel.Critical)
        End Try
    End Sub

    ''' <summary>
    ''' The exit questions alone: an unsaved contact, then the still-running
    ''' question. Returns False when the operator chose to stay. Commits
    ''' nothing, so an in-app update can ask them before it launches anything
    ''' (#1204, repair 1); ExitApplication asks them through here too.
    ''' </summary>
    ''' <remarks>
    ''' <c>Ending</c> holds while they are asked, as it always has, so the
    ''' running-cost sampler does not speak over a question; it is put back as
    ''' it was afterwards, and ExitApplication sets it for itself.
    ''' </remarks>
    Friend Function AskExitQuestions() As Boolean
        Dim endingWas As Boolean = Ending
        Ending = True
        Try
            ' Check for unsaved QSO
            ' Cancel keeps the app open (#1242); offered here only, where it is acted on.
            If Not LogEntry.optionalWrite(offerCancel:=True) Then Return False

            ' The register's exit read (#253) — Noel's ruled priority boundary.
            ' Second, after the unsaved QSO: losing a contact is worse than leaving
            ' instrumentation on, so the higher-stakes question is asked first and
            ' this one is never reached if that one cancelled. Silent unless
            ' something Notable is actually running.
            Return ConfirmStillRunningAtExit()
        Finally
            Ending = endingWas
        End Try
    End Function

    ''' <summary>
    ''' Application exit sequence — cleanup and shutdown.
    ''' Moved from Form1.FileExitToolStripMenuItem_Click during Sprint 11 Phase 11.8.
    ''' Returns False to cancel exit, True to proceed.
    ''' </summary>
    Friend Function ExitApplication() As Boolean
        Ending = True

        ' An in-app update asks these questions itself, BEFORE it launches the
        ' helper or installer (whose wait for this process is only 30
        ' seconds), and marks this one exit as already answered (#1204,
        ' repair 1). Taking the mark clears it, so it never reaches a later
        ' exit. Everything after the questions runs as on any exit.
        Dim answered As Boolean = WpfMainWindow IsNot Nothing AndAlso WpfMainWindow.TakeExitQuestionsAnswered()
        If answered Then
            Tracing.TraceLine("ExitApplication: the exit questions were answered before the update launched")
        ElseIf Not AskExitQuestions() Then
            Ending = False
            Return False
        End If

        ' Nothing may cancel the exit past this point. That makes this the
        ' moment to latch shutting-down: after every chance to cancel, before
        ' teardown begins. From here the boundary refuses new captures,
        ' log-enable requests and restarts, and a connection drop that wins the
        ' race during teardown may archive its own session but may not open a
        ' successor. The existing session stays writable, deliberately — the
        ' closing evidence is exactly what a teardown needs to record.
        TraceCoordinator.LatchShutdown()

        ' Stop sampling: a threshold announcement landing during teardown would
        ' speak over the farewell, and there is nothing useful left to say about
        ' a cost that is about to stop existing.
        StopRunningCostSampler()

        ' The exit is now certain - the two prompts above are the only things
        ' that can cancel it - so this is the first safe point to say so.
        Try
            ' Let any in-flight CW finish its character. Tearing the audio stack
            ' down mid-element truncated it audibly, and a half-sent character
            ' is worse than a slightly slower exit: the operator cannot tell a
            ' clipped exit from a crash. Bounded, so a wedged audio device can
            ' never stop the application closing.
            WpfMainWindow?.WaitForCwIdle(1500)

            ' Say goodbye and WAIT for it. A queued utterance does not survive
            ' process exit - the same reason the greeting had to move to launch.
            ' SpeakAndWait estimates the duration from the text and is itself
            ' capped, so this cannot hang either.
            '
            ' There was never an exit announcement before today: RequestShutdown
            ' held nothing but trace lines, and the "Disconnecting from X" line
            ' that sounds like it should cover this belongs to SelectRadio, the
            ' SWITCH-radios path. The application simply closed in silence.
            Dim radioName As String = Nothing
            If RigControl IsNot Nothing Then radioName = RigControl.RadioNickname

            If Not String.IsNullOrWhiteSpace(radioName) Then
                Radios.ScreenReaderOutput.SpeakAndWait("Disconnecting from " & radioName & ", goodbye")
            Else
                Radios.ScreenReaderOutput.SpeakAndWait("Closing JJ Flexible Radio Access, goodbye")
            End If
        Catch ex As Exception
            ' Never let the farewell stop the exit.
            Tracing.TraceLine("ExitApplication:farewell " & ex.Message, TraceLevel.Warning)
        End Try

        Try
            LogEntry.Close()
            Logs.Done()
            If LookupStation IsNot Nothing Then
                LookupStation.Finished()
            End If
            If Commands IsNot Nothing Then
                Commands.ClusterShutdown()
            End If
            CloseTheRadio()
            If W2WattMeter IsNot Nothing Then
                W2WattMeter.Dispose()
            End If
            setScreenSaver(onExitScreenSaver)
            Tracing.TraceLine("exit:screen saver set:" & onExitScreenSaver.ToString, TraceLevel.Info)
        Catch ex As Exception
            Tracing.TraceLine("ExitApplication:" & ex.Message, TraceLevel.Error)
        End Try
        Tracing.TraceLine("End.")
        ' Close whichever session remains, once, and let the queued archives
        ' finish inside one bounded budget. Shares an operation id with
        ' MyApplication_Shutdown, so whichever hook runs second gets the first
        ' one's ticket rather than archiving anything twice.
        FinalizeTraceForShutdown(TraceSessionOutcome.CleanExit, "ExitApplication clean shutdown")
        Return True
    End Function

    ''' <summary>
    ''' Application initialization — runs after WPF MainWindow is loaded.
    ''' Moved from Form1_Load during Sprint 11 Phase 11.8.
    ''' </summary>
    Friend Sub InitializeApplication()
        Tracing.TraceLine("InitializeApplication: starting", TraceLevel.Info)

        GetConfigInfo()
        CheckUIModUpgradePrompt()

        StationName = getStationName()
        Tracing.TraceLine("StationName:" & StationName, TraceLevel.Info)

        ' Set window title to include station name (was Form1.Text in Form1_Load)
        Dim pgmName = StationName
        If ProgramInstance > 1 Then
            pgmName &= ProgramInstance.ToString
        End If
        If AppShellForm IsNot Nothing Then
            AppShellForm.Text &= " " & pgmName
        End If

        ' Wire operator change handler: the one mechanism (#1072). The operator
        ' in use at startup is recorded first, without notifying anyone (each
        ' store loads its own at startup), then this module's followers.
        ' First, the once-only carry-over at the first start after the upgrade
        ' (#1106, ruled 2026-11-12): the operators listed now start from the
        ' Windows account's silenced messages; one added later starts with none.
        Radios.AdvisorySuppression.CarryOverAtUpgrade(allOperatorUniqueNames())
        ' The same rule for the disconnect offer to save the setup (#1113): the
        ' operators listed now start from the account's audioConfig.xml value.
        Radios.StationSaveOffer.CarryOverAtUpgrade(allOperatorUniqueNames(),
            JJFlexWpf.AudioOutputConfig.Load(BaseConfigDir).OfferStationSaveOnDisconnect)
        Radios.OperatorChange.Establish(BaseConfigDir, currentOperatorUniqueName())
        FollowTheOperatorHere()
        AddHandler Operators.ConfigEvent, AddressOf operatorChanged

        ' Wire WriteText delegates to MainWindow
        WriteText = Sub(tbid, text, clearFlag)
                        WpfMainWindow.WriteText(CType(tbid, JJFlexWpf.MainWindow.WindowIDs), text, 0, clearFlag)
                    End Sub
        WriteTextX = Sub(tbid, s, cur, c)
                         WpfMainWindow.WriteText(CType(tbid, JJFlexWpf.MainWindow.WindowIDs), s, cur, c)
                     End Sub

        ProgramDirectory = IO.Directory.GetCurrentDirectory()
        onExitScreenSaver = setScreenSaver(False)

        ' Apply the correct UI mode now that operators are loaded
        If WpfMainWindow IsNot Nothing AndAlso CurrentOp IsNot Nothing Then
            WpfMainWindow.ApplyUIMode(CType(CurrentOp.CurrentUIMode, JJFlexWpf.MainWindow.UIMode))
        End If

        ' Migrate config files from legacy naming to callsign-based naming.
        ' Must run BEFORE openTheRadio so auto-connect finds renamed config files.
        If CurrentOp IsNot Nothing Then
            PersonalData.MigrateConfigFiles(CurrentOp, BaseConfigDir)
            ' The operator's accessibility file, from the settings root, at
            ' launch rather than only at the first connect. A Settings change
            ' made before any connect (the mode cycle) then writes straight to
            ' this file, and the page shows what was saved. One small XML read.
            Radios.AccessibilityConfig.Load(BaseConfigDir, PersonalData.UniqueOpName(CurrentOp))
        End If

        ' The keyer speed's Settings field works with no radio connected: it
        ' saves into the operator's own keyer file, the folder the radio layer
        ' names OperatorsDirectory (ConfigDirectory plus currentOperatorName),
        ' and the radio layer applies it at the next connect to their own
        ' radio. Asked when used, so a change of operator is followed.
        Radios.KeyerSpeedStore.OperatorDirectory =
            Function() If(CurrentOp Is Nothing, Nothing, BaseConfigDir & "\Radios\" & currentOperatorName())

        openTheRadio(True)

        ' Sprint 30 Track A — the arriving window carries the state.
        '
        ' Startup finished with no radio, so Home is about to be the rescue
        ' page. A screen reader FLUSHES its speech queue on every window
        ' change, and the whole connect flow is window changes, so an
        ' utterance made here would never survive to be heard. What DOES
        ' survive is the title of the window that arrives, which is read on
        ' arrival by definition. Set it once, here, where the title already
        ' lives; a successful connect replaces the whole title through
        ' MainWindow.UpdateTitleBar, so this can never go stale.
        '
        ' Tested against WpfMainWindow.RigControl, NOT the module-level
        ' RigControl: the window's copy is assigned only on a connect that
        ' actually succeeded, and it is what "is a radio connected" means
        ' everywhere else, including MainWindow.EnterRescueModeIfNoRadio.
        '
        ' This said until 2026-08-29 that "a cancelled picker leaves the
        ' module's FlexBase object alive (only the Abort path calls
        ' CloseTheRadio)". CloseTheRadio indeed does not run on a cancel, but
        ' wpfSelectorProc disposes the rig and nulls RigControl itself, so the
        ' module-level copy is Nothing there too. See the longer note in
        ' SelectRadio: the same sentence in both places is where task #386's
        ' premise came from.
        If WpfMainWindow IsNot Nothing AndAlso WpfMainWindow.RigControl Is Nothing _
           AndAlso AppShellForm IsNot Nothing Then
            AppShellForm.Text = NoRadioWindowTitle()
        End If

        Tracing.TraceLine("InitializeApplication: complete", TraceLevel.Info)
    End Sub

    ''' <summary>
    ''' The main window's title with no radio (#848): the one line a fresh launch
    ''' and every end of a session both show.
    ''' </summary>
    Friend Function NoRadioWindowTitle() As String
        Return Radios.MainWindowTitle.NoRadio(StationName, ProgramInstance)
    End Function

#End Region
End Module
