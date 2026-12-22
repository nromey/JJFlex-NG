# deskrun: run window-building tests on a hidden desktop

`deskrun` starts one test project's `dotnet test` on a newly created desktop
that nobody can see, relays its output, returns its exit code, and tears the
desktop and every process it started down afterwards. Task #906.

## Why it exists

`JJFlexWpf.Tests` builds real application windows, and its guard
(`JJFlexWpf.Tests/Infrastructure/DeskGuard.cs`) refuses to do that unless the
windows would be invisible, the run silent, and the settings throwaway.

The test process used to try to make itself invisible by moving its UI thread
onto a private desktop with `SetThreadDesktop`. Under `dotnet test` that call
always fails with ERROR_BUSY (170): the runtime's OLE initialisation gives the
thread a hidden window before any test code runs, and a thread that owns a
window cannot change desktops. So every window-building class refused, and none
of them could run without a person declaring the desk free.

A desktop can be chosen for a whole process when it starts, through
`STARTUPINFO.lpDesktop`, and the processes it starts inherit it. That is all
this tool does. The guard in the test process then reads from Windows that its
thread is already on a desktop that is not shared and is not the one receiving
input, and accepts that as isolation. Sound and settings are still checked
exactly as before.

**On this route the desk-free declaration is not consulted at all** (task
#906 round 2, ruled by Noel 2026-11-06). The windows are hidden whatever it
says, so the only thing it could waive is the sound check, and a run started
here must prove it is silent instead. That is the guarantee: a run through
deskrun is allowed by isolation and silence, never by a declaration, however
the variable reached the test process.

**And the guard reads the declaration only on a POSITIVE reading of the
person's own screen** (round 3): window station `WinSta0`, thread desktop
`Default`, and the input desktop opened, named and equal to it. Where the
process started is kept as its own fact (`LaunchOrigin`), read before any
isolation is attempted, so no fallback can erase it. Any reading that failed,
another window station, Winlogon, the screen saver or a hidden desktop does
not consult it. Round 2 had this the other way round: a hidden desktop whose
input desktop could not be read fell back to the human route and the waiver
came back. A person who declares the desk free and then locks the workstation
is now refused, which is failing closed.

## Using it

Build the test project first; `deskrun` always adds `--no-build`.

```
dotnet build JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64
tools/deskrun/bin/x64/Debug/net11.0-windows/deskrun.exe JJFlexWpf.Tests/JJFlexWpf.Tests.csproj -c Debug -p:Platform=x64 --filter "FullyQualifiedName~DialogEarlyExitTests"
```

- `--timeout SECONDS` before the project sets how long the run may take
  (default 600). After that the whole process tree is killed.
- After the project, only these options are forwarded to `dotnet test`:
  `-c`/`--configuration`, `-p:Platform=` (a plain name and nothing else),
  `--filter`, `--logger` (console or trx only), `--results-directory`,
  `--blame-hang`, `--blame-hang-timeout`, `--no-build`, `--no-restore`,
  `--list-tests`, `--nologo`, `--disable-build-servers` and `-v`/`--verbosity`.
  Anything else is refused before a desktop is created, and the refusal names
  it. A value that itself starts with a dash or a slash is refused too, because
  dotnet can read it as an option of its own.
- Add `--logger "console;verbosity=detailed"` to see each test's own output,
  including the guard's verdict line.

Exit codes: the child's own on a normal finish; 64 when the arguments or the
project's build files were refused (nothing was created); 70 when nothing was
started (no desktop, no job object or its limits, the error mode the child
inherits, not on the console's window station, or the child could not be
created inside the job); 71 when something was left behind (a process or the
desktop); 72 when a window from the job reached any desktop but the hidden
one, or a new crash box appeared on the operator's screen; 73 when the job
made sound; 74 when a watch could not measure; 124 on timeout. A watch result
(72, 73, 74) outranks everything else, then 71, then 124, then the child's
own code. How the job's other processes ended is reported and never changes
the result (see "The crash still reports" below).

## What keeps the windows hidden, and what only watches

**The structural facts come first, and they hold between samples.** A
thread's windows are created on that thread's own desktop. Every process in
the run is born on the hidden desktop (`STARTUPINFO.lpDesktop`) and inside the
job (`PROC_THREAD_ATTRIBUTE_JOB_LIST`), and its children inherit both. And the
job carries UI limits that Windows enforces by refusing the call:

- `JOB_OBJECT_UILIMIT_DESKTOP`: no process in the job can create a desktop or
  switch the visible one, so none can bring the hidden desktop in front of the
  operator, or make another.
- `JOB_OBJECT_UILIMIT_HANDLES`: no using window handles that belong to
  processes outside the job (the operator's own windows, a screen reader's).
- `JOB_OBJECT_UILIMIT_READCLIPBOARD` and `JOB_OBJECT_UILIMIT_WRITECLIPBOARD`:
  the operator's clipboard is neither read nor overwritten.
- `JOB_OBJECT_UILIMIT_SYSTEMPARAMETERS`, `JOB_OBJECT_UILIMIT_DISPLAYSETTINGS`,
  `JOB_OBJECT_UILIMIT_EXITWINDOWS` and `JOB_OBJECT_UILIMIT_GLOBALATOMS`: no
  changing system settings or the display, no logging off, and no shared
  global atom table.

All eight were tried against the five real-window entries (task #906 round 3)
and every entry passes under all of them, so all eight are kept. If a future
test needs one lifted, lift that one with a reason, never the desktop limit.
`SwitchDesktop` being refused is Windows' documented behaviour for that limit;
it was deliberately NOT tested live, because a `SwitchDesktop` that succeeded
would put the hidden desktop on the operator's screen. `CreateDesktop` being
refused was tested: inside the job the guard's fallback reports
`CreateFailed`, where on the operator's desk it creates one.

Sound is kept off structurally by the test process's own `QuietRun` gate,
which the guard requires before it allows a window.

**A crash must not put a box on the operator's screen (task #906 round 4).**
On 2026-11-23 a test host crashed under deskrun (a dialog's `Loaded` handler
threw, #907) and Windows put a "dotnet.exe - Application Error" box, owned by
csrss with one OK button, on the VISIBLE desktop, where the screen reader read
it every time focus fell to it. The hidden desktop cannot hide that box: it is
drawn on the input desktop by csrss (and Windows Error Reporting's dialog by
WerFault), neither of which is in the job. Two preventions, both set before
the child exists and both read back:

- **The job's `JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION`**, beside
  kill-on-close. Windows applies it to every process in the job, whatever its
  parent did: when an exception reaches the operating system's
  unhandled-exception filter, there is no box and no error report, and the
  process simply ends with the exception code as its exit code. This is the
  one that does not depend on any process's own settings. .NET sends an
  unhandled managed exception to that filter ("Let unhandled exceptions except
  stack overflow go to the OS", `WatsonLastChance` in CoreCLR's `excep.cpp`).
- **The launcher's own error mode, `SEM_FAILCRITICALERRORS |
  SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX` (0x8003)**, set before
  `CreateProcess` and inherited, because deskrun never passes
  `CREATE_DEFAULT_ERROR_MODE` and neither does .NET's `Process.Start` (read in
  `Process.Windows.cs` at dotnet/runtime v10.0.0, and in VSTest 17.11.1's (the same in 18.13.0)
  `ProcessHelper`, which calls it with `UseShellExecute` false; round 4 cited
  `SafeProcessHandle.Windows.cs`, which Codex found is not where .NET 10 makes
  that call), which is how dotnet starts vstest and vstest starts testhost. It also covers what the job limit does not: the
  critical-error box a failed DLL or disk access can raise, and the runtime's
  own fatal errors (`Environment.FailFast`, a stack overflow), which do not go
  through the unhandled-exception filter. The runtime's own `WindowsEventLog` test
  suppresses both its unhandled-exception and its fail-fast dialogs exactly
  this way. Before trusting the read-back for other processes, the launcher
  checks it against its own `GetErrorMode` and refuses (70) if they disagree.

**The error mode is not a guarantee on its own, and that was measured.** A
process can change its own error mode, and a process started with
`CREATE_DEFAULT_ERROR_MODE` does not inherit it. In the 2026-11-23
DialogInvariantTests run the test host's own mode read 0x0001 (no fault-box
flag) at some point in 593 readings, and 334 short-lived WebView2 helper
processes read 0x0001 throughout. The run's crash still raised no box. That
is why the job limit is the load-bearing one, and why each job process's
error mode is reported at the end of every run, readings without the flags
counted, rather than assumed.

**The crash still reports, and the report decides nothing (round 5).**
deskrun holds a handle on every process it SEES in the job and reads its exit
code when it ends. That is a sample: a process is seen only if it was alive at
one of the job-list samples, about every 250 ms, so one born and gone between
two is not in the report at all (it was in the job, so the job's limits
applied to it all the same). The report says so once, in its heading.

- An exit code shaped like an exception is reported as "ended with exception
  code X", with the code in words: any 0xE... customer code (where .NET's
  unhandled-exception 0xE0434352 lives), one of Windows' own fault codes such
  as 0xC0000005 or 0xC000041D, or one of the .NET runtime's own fatal codes.
  Those last are HRESULTs the runtime passes to `TerminateProcess`, not
  Windows exception codes: `Environment.FailFast` ends with 0x80131623
  (`COR_E_FAILFAST`, measured on this machine's .NET 10 runtime; round 4 had
  assumed 0xC0000409 and missed it), a .NET stack overflow with 0x800703E9
  (`COR_E_STACKOVERFLOW`) and a fatal error inside the runtime with 0x80131506
  (`COR_E_EXECUTIONENGINE`). The last two are read from dotnet/runtime v10.0.0
  (`eepolicy.cpp`'s `HandleFatalError` and `HandleFatalStackOverflow`,
  `excep.cpp`'s `CrashDumpAndTerminateProcess`, `corerror.xml` for the values)
  and were not provoked live.
- It is called an exception code, not a crash, because it is only a number:
  an ordinary `Environment.Exit` with the same number, no exception anywhere,
  reads the same.
- An exit with an ordinary error status (0xC00000BB, for example, which 334
  WebView2 helpers ended with in one run) is reported as an error status.
- A read that fails is reported as the failure it is: "exit not read" with
  the Windows error when the process had ended but its exit code could not be
  read, "state not read" when waiting on it failed, and "not followed" when it
  could not be opened or its membership of the job could not be checked.
  Round 4 reported a failed exit read as "still running".

**None of it changes the run's exit code.** Round 4 made an exception-shaped
exit seen here end an otherwise passing run at 75, and Codex's re-check showed
that promise could not be kept: the same crash ended at 0 when it was fast
and at 75 when it was slow, and an ordinary exit with an exception-shaped
number failed a passing run. Job notifications through a completion port
would not close the gap either: the documentation of
`JOBOBJECT_ASSOCIATE_COMPLETION_PORT` calls their delivery not guaranteed. So
the exit code is the child's own: a run whose test host crashed already fails
through `dotnet test`'s own "test host process crashed" (exit 1), and a
grandchild that a passing test started, waited on and checked is that test's
business.

**Then the watches, which are SAMPLING TRIPWIRES, not proofs.** They look
often for the case where the facts above did not hold, and end the run when
they see it. Both report at the end of every run, including the clean ones,
and both finish one full pass before the child runs a single instruction.

- **Windows.** Every 100 ms, every desktop in the window station is
  enumerated, the input desktop (the operator's screen) included and named as
  such, and each top-level window's owner is judged against the job. A window
  whose process was not in that pass's snapshot of the job is judged against
  the job's own process list read again at that moment (once per process per
  pass), so a descendant born after the snapshot still counts as the job's. A
  job window on any desktop but the hidden one kills the job at once and the
  run exits 72, naming the window's class, title and process. The hidden
  desktop is enumerated by the same code and its job windows are counted and
  listed: that is the proof the watch can see a test window at all.
- **Crash boxes (round 4), the catch for when the prevention above failed.**
  On every pass, each dialog-class (`#32770`) top-level window on the input
  desktop owned by csrss, WerFault or WerFaultSecure is compared with the ones
  there at the first pass, which finishes before the child runs. A new one
  kills the job at once and the run exits 72, naming it. It cannot be proved
  to be the run's, since its owner is not in the job (another program crashing
  at the same moment would trip it too); the run fails either way, and the box
  is left for the operator. Boxes already there when the run started are
  listed at the end and never blamed on the run: the 2026-11-23 box sat on the
  screen through every round 4 run, and was listed as already there each time.
  Each box is described while the input desktop's handle is still open: once
  it is closed, every read of the window fails with Windows error 1400, and
  until round 6 those failures were printed as values, so the box read as an
  empty, hidden window of process 0. A read that fails is now said as "not
  read" with its error.
- **Sound.** About every 6 ms, every audio session on every active render
  endpoint has its peak meter read; sessions are re-listed every 200 ms and
  endpoints every 2 s. A session owned by a process that was ever in the job,
  whose peak ever leaves zero, kills the job and the run exits 73. A session
  from the job that stays at zero (digital silence) passes. The watch only
  reads meters; it never opens an audio stream. Each other process's loudest
  moment is listed too, because sound the job causes could be rendered by
  another process (a screen reader speaking about a window): that cannot be
  attributed from here, but a reader can see whether it happened.

**What a sample can miss, named rather than chased.** A job process can
still OPEN an existing desktop by name (`OpenDesktop`), put a thread on it
(`SetThreadDesktop`, which the desktop limit does not cover) and show a window
there; one that lives for less than a sample can come and go unseen (Codex
showed a 5 ms window doing so). A burst of sound shorter than a meter sample,
a session that opens and closes between two listings, a process that joins
and leaves the job between two looks, and a cross-process session (which has
no single owner) can each be missed by the sound watch. The watches make
anything longer than a sample fatal; they do not make the rest impossible.

**Every look must succeed.** A watch that cannot measure ends the run at 74,
naming what failed, and never reports success: the audio service failing to
start, an endpoint or session listing failing, a peak meter read failing (no
longer read as zero), a session whose owner or kind cannot be read, the
desktop listing failing or not including deskrun's own desktop, a desktop
that exists and cannot be opened, a window enumeration failing, the input
desktop failing to open (for example a locked workstation; the guard would
not have started a window test in that state anyway), the job's own process
list failing (no longer read as empty), a watch not finishing its first pass
before the child would start or its last pass after it ends, and the clean-up
checks (the job's process count, or whether the desktop is gone) failing to
read. When the failure comes before the first pass completes, the child is
never resumed.

## WebView2 does not render inside the job (task #1286)

Measured 2026-11-24 with `WebView2InJobTests` (one window, one WebView2
control, a throwaway browser profile): WebView2's browser process starts and
reports itself ready, then every renderer it launches fails at once
(`RenderProcessExited`, reason `LaunchFailed`, exit code 0x12) and the page
never renders. In one full sweep the job-list sampler saw 316 helpers end
with 0xC00000BB (STATUS_NOT_SUPPORTED).

Each of the job's UI limits except the desktop limit was lifted in turn, one
per run, with that test alone: none of the seven made the page render. The
desktop limit was not lifted, because it is what stops a job process making
the hidden desktop the visible one. Which limit, or which other property of
the job or the hidden desktop, stops the renderers is NOT established; no
run lifted two limits together or turned off WebView2's own sandbox.

So the dialog sweep runs with no WebView2 runtime at all (repair 1):
`NoWebView2Runtime` points `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER`, in the test
process only and only for the sweep, at an empty folder inside the run's
throwaway settings tree. A dialog hosting WebView2 then takes its own
no-runtime path, a state an operator without the runtime meets, and no
browser starts. Of the dialogs hosting WebView2, only `AboutDialog` is
constructible by the sweep; it is inspected in its plain-text fallback.
`FixerDialog` and `HtmlInfoDialog` have no accessible constructor and are
reported as such, as before. `AuthDialog` stays on the declared skip list.
This also keeps the sweep out of the operator's own WebView2 profile
(`%LocalAppData%\JJFlexRadio\WebView2`), which the throwaway settings tree
does not redirect. `WebView2InJobTests` keeps the choice honest: through
deskrun it asserts the page does NOT render, so the day it does, it fails.
Neither the limits nor the job were changed.

## What it refuses

- **No project, or a solution.** Exactly one project file is required. A bare
  `dotnet test` builds and runs every test project in the solution, which is
  how windows reached the operator's screen twice in August 2026.
- **Every way to set testhost's environment or settings from the command
  line.** These refusals are now the SECOND layer: the guard no longer
  consults the declaration on this route, so they matter for settings, not for
  the declaration. VSTest installs environment variables in testhost after the launcher
  has built dotnet's environment: from `--environment`/`-e`, from a
  `--settings`/`-s` file, from inline settings after a bare `--`, and from
  properties that choose a settings file (`RunSettingsFilePath`,
  `VSTestSetting`, `VSTestCLIRunSettings`). Those, any other `-p:` property,
  response files, data collectors, adapter paths and anything unknown are all
  refused, because the options are an allowlist.
- **A project whose own build files can choose settings.** The project file,
  and every `Directory.Build.props` and `Directory.Build.targets` from its
  folder up to the drive root, must not mention a runsettings file, a VSTest
  property, or a redirection of the build's imports, and must not carry an
  explicit `<Import>` (its contents are not read here). A `Directory.Build.rsp`
  anywhere above the project is refused, because it adds arguments to every
  build. None of these exists today; the check refuses the day one appears.
- **Inherited variables that act as settings or inject code.** MSBuild reads
  every environment variable as a property, so a variable named like a VSTest
  property chooses settings as surely as `-p:` does. The child does not get
  `JJFLEX_TIER1_DESK_FREE`, anything starting `VSTest` or `VSTEST_`,
  `RunSettingsFilePath`, the `CustomBeforeMicrosoft*`/`CustomAfterMicrosoft*`
  and `DirectoryBuild*` import redirections, the startup-hook variable or the
  profiler variables. The launcher says which it removed. It never sets the
  desk-free variable.
- **A desktop it did not create.** If the generated name already exists, it
  stops, because `CreateDesktop` would quietly open the existing one.
- **Starting without a cleanup guarantee.** The child is created already
  inside a kill-on-close job object (`PROC_THREAD_ATTRIBUTE_JOB_LIST`), so
  there is no moment at which it exists outside the job, and it inherits only
  its three pipe ends. Before it resumes, the launcher checks it is in the job;
  if anything about that fails, it is killed unrun. There is no fallback to
  assigning it afterwards: a launcher killed in that gap used to leave a
  suspended child behind.

## What it guarantees afterwards

Every process that ever ran in the job is recorded by id and start time. After
the run the launcher waits for them to finish, kills any that have not, checks
the job's own count is zero, checks each recorded process is gone, closes the
desktop and checks the desktop no longer exists. It prints one line for the
process tree and one for the desktop on every run. The job is also set to kill
everything when its handle closes, so a launcher that is itself killed takes
its children with it.

## What it does not do

It does not make a run silent and it does not redirect settings. Those are the
test process's own guards (`QuietRun`, `TestSettingsRoot`), and they are still
required; the sound watch above measures the result rather than trusting it.
`JJFLEX_TIER1_PRIVATE_DESKTOP` is passed through untouched, so if someone set
it to 0 the run refuses rather than the launcher overriding them. The guard
reads where the process started even then, so 0 plus the declaration still
refuses on this route.

The child is told the desktop's name in `JJFLEX_DESKRUN_DESKTOP`, for whoever
reads the log. The guard never reads it; a test forges it to prove that.

## For lifecycle and fault tests only

`--lifecycle-barrier after-create` or `--lifecycle-barrier after-resume`,
given before the project, makes the launcher print a `BARRIER` line naming
itself and its child and then wait to be killed, so a test can kill it at
exactly that point and check the child went with it. It is a launcher option,
consumed before the project and never forwarded, so nothing after the project
can reach it. If nobody kills the launcher within two minutes it carries on.

`--inject-fault NAME`, given before the project, makes one of the launcher's
own watches fail, so the 74 path can be proven against the real launcher:
`audio-init`, `audio-endpoints`, `audio-sessions`, `audio-peak`,
`audio-peak-late` (about a second in, after the child is running),
`window-enum` and `job-list`. `stale-snapshot` is not a failure but a positive
control: each window pass starts from an empty snapshot of the job, so every
job window must be attributed by the fresh read, and the run should pass. Same
rules as the barrier: a launcher option, consumed before the project, never
forwarded, and the launcher says when one is in use.

## Closed at the guard, not here

Codex's re-check of repair round 1 found three more ways to put the
declaration back into the test process after the launcher strips it: a
`--filter` value that dotnet reads as `--environment` (now also refused here,
since that costs a few lines), an `<Import` split across lines that the
build-file scan misses, and an inherited `MSBuildUserExtensionsPath` whose
`ImportAfter` files nothing here reads. The last two, and any further route
through MSBuild's import graph, are closed at the guard: on this route the
declaration is not consulted, so putting it back changes nothing. They are
deliberately not chased further here; that graph has no end.

## What it cannot close

Code that the test process runs can still set its own environment; on this
route that no longer matters for the declaration, which is not read. It cannot
create or switch desktops (the job's desktop limit), but it can open an
existing one by name and put a thread or a new process there; a window it
shows there for longer than a sample kills the run (exit 72), one shorter than
a sample may not. It can ask an already-running program (a browser, Explorer,
a COM server, a screen reader) to open a window or make a sound on its behalf:
that program is outside the job, so neither watch can attribute what it does,
the handle limit stops it reaching that program's windows but not every other
channel, and the job cannot clean it up. The guard and the job contain a test
run, not a hostile one.
