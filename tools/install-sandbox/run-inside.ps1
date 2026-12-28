#requires -Version 5.1
<#
The installer's tests, run INSIDE Windows Sandbox by make-sandbox.ps1's .wsb
(#1506, #1522). It installs, uninstalls and deletes program folders, so it
refuses to run anywhere but in the sandbox. NEVER RUN IT BY HAND ON A REAL
COMPUTER, not even to see it refuse.

One line per check in results.txt: PASS, FAIL or NOT CHECKED, the case, what was
expected, and what was seen. A NOTE line is a fact, not a verdict. When something
a case rests on is not so, its line is a FAIL and the case stops there. The last
line is DONE; a file without it is a run that did not finish.

The cases, each from a cleared machine:
  Clean         4.3 on a clean Windows: files, helper, start, uninstall.
  Stranger      files of the operator's own in 4.3's folder and its runtimes:
                uninstall leaves them, and nothing else.
  Old32         32-bit 4.1.16.44, then 4.3: the old folder is gone, the settings
                are identical, one uninstall entry, shortcuts to the new program.
  Old32Stranger the same with files of the operator's own in the old folder.
  Old32Other    a 32-bit copy in a folder that is not named JJFlexRadio: it is
                left alone, every file of it, and 4.3 goes to its own folder.
  Old32Junction a 32-bit copy reached through a junction named JJFlexRadio, in a
                folder it shares with other people's files: every file survives.
  Old32NoUninstaller  the old copy's uninstaller is missing: 4.3 stops, and
                nothing changed.
  Old64         64-bit 4.1.16.44 in its usual folder, then 4.3 on top.
  Old64Custom   the same in a folder of the operator's own, with spaces.
  Both          32-bit, then 64-bit, then 4.3: both dealt with.
  Old32Running  32-bit copy running while 4.3 installs silently: it stops, and
                nothing of the old copy is touched. Then closed, and it installs.
  Running64     4.3 running while 4.3 installs silently, as our updater does it.
                Left open: the installer waits, stops, and changes nothing.
                Closed ten seconds in: it goes ahead and every file is right.

What this cannot show: the message boxes. Every install here is silent, and a
silent install shows none (that itself is checked). And 4.1.16.44 needs a .NET
this clean Windows does not have, so "running" is its program held open by its
own "install .NET" box; the program file is locked all the same.
#>
param([string] $Case = 'Clean,Stranger,Old32,Old32Stranger,Old32Other,Old32Junction,Old32NoUninstaller,Old64,Old64Custom,Both,Old32Running,Running64')

$ErrorActionPreference = 'Stop'

# Is this Windows Sandbox? Asked of Windows itself, never of environment variables
# or folders, which anyone can have. The sandbox signs in as WDAGUtilityAccount,
# the built-in account whose SID ends in -504; on an ordinary computer that
# account is disabled, so nobody is signed in as it. And the machine must be a
# Hyper-V virtual one. Pure, so a test can call it with values.
function Test-IsSandbox([string] $Sid, [string] $Manufacturer, [string] $Model) {
  return ($Sid -match '^S-1-5-21-\d+-\d+-\d+-504$' -and $Manufacturer -eq 'Microsoft Corporation' -and $Model -eq 'Virtual Machine')
}

$machine = Get-CimInstance Win32_ComputerSystem
$sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
if (-not (Test-IsSandbox $sid $machine.Manufacturer $machine.Model)) {
  Write-Host 'STOPPED, nothing was done. This script deletes program folders and settings and runs in Windows Sandbox only.'
  Write-Host "Seen: account $sid, machine '$($machine.Manufacturer)' '$($machine.Model)'"
  exit 1
}
if (-not (Test-Path 'C:\jjf-in\inputs.txt') -or -not (Test-Path 'C:\jjf-out')) {
  Write-Host 'STOPPED, nothing was done. The folders make-sandbox.ps1 maps are not here.'
  exit 1
}

$in = 'C:\jjf-in'
$results = 'C:\jjf-out\results.txt'
$pf64 = $env:ProgramW6432
$pf32 = ${env:ProgramFiles(x86)}
$settings = Join-Path $env:APPDATA 'JJFlexRadio'
$key = 'HKLM:\SOFTWARE\WOW6432Node\JJFlexRadio'
$native = 'runtimes\win-x64\native'
$script:current = 'setup'

function Write-Line([string] $Text) { Add-Content -LiteralPath $results -Value $Text -Encoding UTF8 }
function Test-Fact([string] $Expected, [bool] $Ok, [string] $Saw) {
  $word = if ($Ok) { 'PASS' } else { 'FAIL' }
  Write-Line ('{0}  [{1}]  {2}  Saw: {3}' -f $word, $script:current, $Expected, $Saw)
}

# Something the rest of the case rests on: when it is not so, the case ends here
# rather than print passes that mean nothing.
function Confirm-Fact([string] $Expected, [bool] $Ok, [string] $Saw) {
  Test-Fact $Expected $Ok $Saw
  if (-not $Ok) { throw 'the line above failed, so the rest of this case was not run' }
}
function Confirm-Setup([string] $Expected, [bool] $Ok, [string] $Saw) { Confirm-Fact "set up: $Expected" $Ok $Saw }

Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class Boxes {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
  // Every visible window of a process, as "class: title"; close = send WM_CLOSE to message boxes.
  public static string[] Of(int pid, bool close) {
    var found = new List<string>();
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != (uint)pid || !IsWindowVisible(h)) return true;
      var c = new StringBuilder(256); GetClassNameW(h, c, 256);
      var t = new StringBuilder(512); GetWindowTextW(h, t, 512);
      found.Add(c + ": " + t);
      if (close && c.ToString() == "#32770") PostMessageW(h, 0x10, IntPtr.Zero, IntPtr.Zero);
      return true;
    }, IntPtr.Zero);
    return found.ToArray();
  }
}
'@

# Runs an installer. The old ones show their welcome box even when silent (it has
# no /SD), so -CloseBoxes answers it. Every window seen is returned. -Close is a
# running program to end ten seconds in, as an app that is closing would.
function Invoke-Installer([string] $Name, [string] $Arguments = '/S', [switch] $CloseBoxes, [int] $Seconds = 300, $Close = $null) {
  $closeAt = (Get-Date).AddSeconds(10)
  $p = Start-Process -FilePath (Join-Path $in $Name) -ArgumentList $Arguments -PassThru
  $null = $p.Handle   # or ExitCode is empty in Windows PowerShell
  $seen = @{}
  $until = (Get-Date).AddSeconds($Seconds)
  while (-not $p.HasExited -and (Get-Date) -lt $until) {
    foreach ($w in [Boxes]::Of($p.Id, [bool] $CloseBoxes)) { $seen[$w] = $true }
    if ($Close -and (Get-Date) -ge $closeAt -and -not $Close.HasExited) { $Close.Kill() }
    Start-Sleep -Milliseconds 200
  }
  if (-not $p.HasExited) { $p.Kill(); return [pscustomobject]@{ Exit = 'timed out'; Windows = @($seen.Keys) } }
  return [pscustomobject]@{ Exit = $p.ExitCode; Windows = @($seen.Keys) }
}

# Shares the file, so a running program can be read. Not Get-FileHash, which
# Windows PowerShell started from PowerShell 7 can fail to find.
function Get-Sha([string] $Path) {
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite, Delete')
  try { return ([BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
  finally { $stream.Dispose(); $sha.Dispose() }
}

function Get-TreeText([string] $Path) {
  if (-not (Test-Path -LiteralPath $Path)) { return '(no folder)' }
  $lines = Get-ChildItem -LiteralPath $Path -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
    '{0} {1}' -f (Get-Sha $_.FullName), $_.FullName.Substring($Path.Length)
  }
  return ($lines -join "`n")
}

function New-Settings {
  New-Item -ItemType Directory -Force -Path (Join-Path $settings 'Radios\0000-1111') | Out-Null
  Set-Content -LiteralPath (Join-Path $settings 'MARKER.txt') -Value 'the installer must not touch this'
  Set-Content -LiteralPath (Join-Path $settings 'KeyDefs.xml') -Value '<KeyDefs test="1" />'
  Set-Content -LiteralPath (Join-Path $settings 'Radios\0000-1111\config.xml') -Value '<config test="1" />'
  [System.IO.File]::WriteAllBytes((Join-Path $settings 'binary.dat'), [byte[]](0..255))
}

function Get-UninstallEntries {
  $roots = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall',
    'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
  foreach ($r in $roots) {
    if (-not (Test-Path $r)) { continue }
    foreach ($k in Get-ChildItem $r) {
      $name = $k.GetValue('DisplayName')
      if ($k.PSChildName -like '*JJFlex*' -or "$name" -like '*JJ*Flex*') { "$r\$($k.PSChildName) = $($k.GetValue('UninstallString'))" }
    }
  }
}

function Get-InstallDir { if (Test-Path $key) { (Get-Item $key).GetValue('Install_Dir') } else { '(no key)' } }

# The files under a folder, by path from it.
function Get-Names([string] $Path) {
  @(Get-ChildItem -LiteralPath $Path -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($Path.Length + 1) })
}

# Every installed file against the list make-sandbox.ps1 made from the build, so
# neither a mix of two versions nor an old copy with its own manifest can pass.
# A list that is missing, empty or cut short is itself an answer: wrong.
function Get-WrongFiles([string] $Folder, [string] $List) {
  if (-not (Test-Path -LiteralPath $List)) { return 'there is no list of expected files' }
  $lines = @([System.IO.File]::ReadAllLines($List) | Where-Object { $_ })
  if ($lines.Count -lt 300 -or $lines[0] -ne "count $($lines.Count - 1)") { return "the list of expected files is short: $($lines.Count) lines" }
  foreach ($line in $lines | Select-Object -Skip 1) {
    if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { "unreadable line in the list: $line"; continue }
    $hash = $Matches[1]; $name = $Matches[2]
    $full = Join-Path $Folder $name
    if (-not (Test-Path -LiteralPath $full)) { "$name is missing" }
    elseif ((Get-Sha $full) -ne $hash) { "$name differs" }
  }
}

# The state 4.3 must leave, whatever was there before.
function Test-Installed([string] $Folder) {
  $wrong = @(Get-WrongFiles $Folder (Join-Path $in 'expected-files.txt'))
  Test-Fact 'every file is the new version''s, by the list made from the build' ($wrong.Count -eq 0) ("$($wrong.Count) wrong: " + (@($wrong | Select-Object -First 5) -join ', '))
  Test-Fact "jjflexible.exe is in $Folder" (Test-Path -LiteralPath (Join-Path $Folder 'jjflexible.exe')) ("$(@(Get-ChildItem -LiteralPath $Folder -ErrorAction SilentlyContinue).Count) items there")
  Test-Fact 'the old JJFlexRadio.exe is not beside it' (-not (Test-Path -LiteralPath (Join-Path $Folder 'JJFlexRadio.exe'))) $Folder
  $missing = @('exe', 'SOURCE.txt', 'COPYING.txt', 'WDSP-NOTICE.txt', 'FFTW-COPYRIGHT.txt', 'FFTW-AUTHORS.txt' | Where-Object {
      -not (Test-Path -LiteralPath (Join-Path $Folder "$native\jjflex-wdsp-helper.$_")) })
  Test-Fact 'the WDSP helper and its notices are in place' ($missing.Count -eq 0) ('missing: ' + ($missing -join ', '))
  Test-Fact 'the registry names that folder' ((Get-InstallDir) -eq $Folder) (Get-InstallDir)
  $entries = @(Get-UninstallEntries)
  Test-Fact 'there is one uninstall entry and it is that folder''s' ($entries.Count -eq 1 -and $entries[0].Contains("$Folder\uninstall.exe")) ($entries -join ' ; ')
  $shell = New-Object -ComObject WScript.Shell
  foreach ($place in 'CommonDesktopDirectory', 'CommonPrograms') {
    $link = Join-Path ([Environment]::GetFolderPath($place)) 'JJFlexRadio.lnk'
    $target = if (Test-Path -LiteralPath $link) { $shell.CreateShortcut($link).TargetPath } else { '(no shortcut)' }
    Test-Fact "the $place shortcut starts the new program" ($target -eq (Join-Path $Folder 'jjflexible.exe')) $target
  }
}

function Install-Old([string] $Name, [string] $Arguments, [string] $Folder) {
  $r = Invoke-Installer $Name $Arguments -CloseBoxes
  Confirm-Setup "$Name installed to $Folder" ("$($r.Exit)" -eq '0' -and (Test-Path -LiteralPath (Join-Path $Folder 'JJFlexRadio.exe'))) ("exit $($r.Exit); windows: " + ($r.Windows -join ' ; '))
}

function Install-New([string] $Expect = '0', $Close = $null) {
  $r = Invoke-Installer 'new.exe' '/S' -Close $Close
  Confirm-Fact "4.3's silent install ends with exit code $Expect" ("$($r.Exit)" -eq $Expect) "$($r.Exit)"
  Test-Fact '4.3''s silent install shows no window' ($r.Windows.Count -eq 0) ($r.Windows -join ' ; ')
}

function Clear-Machine {
  Get-Process -Name 'jjflexible', 'JJFlexRadio', 'jjflex-wdsp-helper' -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 1
  # The link alone, never what it points at.
  $link = Get-Item -LiteralPath 'C:\My Radio\JJFlexRadio' -Force -ErrorAction SilentlyContinue
  if ($link -and ($link.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) { [System.IO.Directory]::Delete($link.FullName) }
  foreach ($p in "$pf64\JJFlexRadio", "$pf32\JJFlexRadio", "$pf64\jjshaffer", "$pf32\jjshaffer", 'C:\My Radio', $settings) {
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
  }
  foreach ($k in $key, 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\JJFlexRadio') {
    if (Test-Path $k) { Remove-Item $k -Recurse -Force }
  }
  foreach ($place in 'CommonDesktopDirectory', 'CommonPrograms') {
    Remove-Item -LiteralPath (Join-Path ([Environment]::GetFolderPath($place)) 'JJFlexRadio.lnk') -Force -ErrorAction SilentlyContinue
  }
}

# The uninstaller copies itself away and returns at once. It is over when its
# last step, removing itself, is done; what follows that takes no time.
function Uninstall-New([string] $Folder) {
  Start-Process -FilePath (Join-Path $Folder 'uninstall.exe') -ArgumentList '/S' -Wait
  $until = (Get-Date).AddSeconds(90)
  while ((Test-Path -LiteralPath (Join-Path $Folder 'uninstall.exe')) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
  Start-Sleep -Seconds 5
}

# Files that are not ours, in the folders that are.
function New-StrangerFiles([string] $Folder) {
  foreach ($name in 'operator-notes.txt', 'runtimes\operator-file.txt') {
    Set-Content -LiteralPath (Join-Path $Folder $name) -Value 'the operator''s own'
  }
}

function Test-StrangerCase {
  $dir = "$pf64\JJFlexRadio"
  Install-New
  Confirm-Setup '4.3 is installed' (Test-Path -LiteralPath (Join-Path $dir 'jjflexible.exe')) $dir
  New-StrangerFiles $dir
  Uninstall-New $dir
  $left = @(Get-Names $dir | Sort-Object)
  Test-Fact 'uninstall leaves the operator''s two files and nothing else' (($left -join '|') -eq 'operator-notes.txt|runtimes\operator-file.txt') ($left -join ' ; ')
}

function Test-CleanCase {
  $dir = "$pf64\JJFlexRadio"
  Confirm-Setup 'no .NET is installed here' (-not (Test-Path "$pf64\dotnet\shared")) "$pf64\dotnet"
  Install-New
  Test-Installed $dir

  $client = Join-Path $in 'jjflex-wdsp-client.exe'
  if (Test-Path -LiteralPath $client) {
    $answer = @(& $client info --helper (Join-Path $dir "$native\jjflex-wdsp-helper.exe"))
    $pinned = (Select-String -LiteralPath (Join-Path $dir "$native\jjflex-wdsp-helper.SOURCE.txt") -Pattern '^Commit: ([0-9a-f]{12})').Matches[0].Groups[1].Value
    Test-Fact 'the installed helper answers, as the commit its SOURCE file names' ("$($answer[0])" -match "helper $pinned") "$($answer[0])"
  }
  else { Write-Line 'NOT CHECKED  [Clean]  the installed helper answers: no client was given' }

  $p = Start-Process -FilePath (Join-Path $dir 'jjflexible.exe') -PassThru
  $null = $p.Handle
  Start-Sleep -Seconds 30
  $windows = @([Boxes]::Of($p.Id, $false))
  $state = if ($p.HasExited) { "exit code $($p.ExitCode)" } else { 'running' }
  Test-Fact 'the app is running 30 seconds after it was started' (-not $p.HasExited) $state
  # A copy without its own .NET puts up a box that names it, from the same process.
  Test-Fact 'the app shows a window, and none asks for .NET' ($windows.Count -gt 0 -and @($windows -match '\.NET').Count -eq 0) ($windows -join ' ; ')
  $trace = Join-Path $settings 'JJFlexRadioTrace.txt'
  # With no sound and no screen reader here, the app says in a box that it cannot
  # speak and waits. The log is opened after that, so the box is answered first.
  for ($i = 0; $i -lt 30 -and -not (Test-Path -LiteralPath $trace); $i++) { $null = [Boxes]::Of($p.Id, $true); Start-Sleep -Seconds 1 }
  Start-Sleep -Seconds 10
  Write-Line "NOTE  [$($script:current)]  windows once that box was answered: $(@([Boxes]::Of($p.Id, $false)) -join ' ; ')"
  Test-Fact 'the app wrote its trace, so its own code ran' (Test-Path -LiteralPath $trace) $trace
  if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit(10000) | Out-Null }
  Start-Sleep -Seconds 2
  if (Test-Path -LiteralPath $trace) { Copy-Item -LiteralPath $trace -Destination 'C:\jjf-out\Clean-trace.txt' }

  $before = Get-TreeText $settings
  Uninstall-New $dir
  $left = @(Get-ChildItem -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
  Test-Fact 'uninstall leaves nothing in Program Files' (-not (Test-Path -LiteralPath $dir)) ($left -join ' ; ')
  Test-Fact 'uninstall leaves no uninstall entry and no key' (@(Get-UninstallEntries).Count -eq 0 -and -not (Test-Path $key)) ((@(Get-UninstallEntries) -join ' ; ') + ' ' + (Get-InstallDir))
  Test-Fact 'uninstall leaves the settings alone' ($before -eq (Get-TreeText $settings)) $settings
}

function Test-Old32Case {
  New-Settings
  $before = Get-TreeText $settings
  Install-Old 'old32.exe' '/S' "$pf32\JJFlexRadio"
  Install-New
  Test-Installed "$pf64\JJFlexRadio"
  $left = @(Get-ChildItem -LiteralPath "$pf32\JJFlexRadio" -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
  Test-Fact 'the old 32-bit folder is gone' (-not (Test-Path -LiteralPath "$pf32\JJFlexRadio")) ('left: ' + ($left -join ' ; '))
  Test-Fact 'the settings are identical, by hash' ($before -eq (Get-TreeText $settings)) "$settings, $(@($before -split "`n").Count) files"
}

function Test-Old32StrangerCase {
  Install-Old 'old32.exe' '/S' "$pf32\JJFlexRadio"
  New-StrangerFiles "$pf32\JJFlexRadio"
  Install-New
  Test-Installed "$pf64\JJFlexRadio"
  $left = @(Get-Names "$pf32\JJFlexRadio")
  Test-Fact 'the operator''s file in the old folder survives' ($left -contains 'operator-notes.txt') ($left -join ' ; ')
  Test-Fact 'nothing of ours is left there' (@($left | Where-Object { $_ -notlike '*operator-*' }).Count -eq 0) ($left -join ' ; ')
  # Not a verdict: 4.1.16.44's own uninstaller deletes "runtimes" with what is in
  # it, and running it is what was ruled. That is accepted in a folder ours by name.
  Write-Line "NOTE  [Old32Stranger]  the operator's file in the old runtimes folder is still there: $($left -contains 'runtimes\operator-file.txt') (False is expected: the old version's own uninstaller deletes that folder whole)"
}

function Test-Old32OtherCase {
  $dir = 'C:\My Radio\Old Copy'
  Install-Old 'old32.exe' "/S /D=$dir" $dir
  $before = Get-TreeText $dir
  Install-New
  Test-Fact 'the old copy was not touched, by hash' ($before -eq (Get-TreeText $dir)) $dir
  Test-Installed "$pf64\JJFlexRadio"
}

function Test-Old32JunctionCase {
  $shared = 'C:\My Radio\Shared'
  $link = 'C:\My Radio\JJFlexRadio'
  New-Item -ItemType Directory -Force -Path $shared | Out-Null
  New-Item -ItemType Junction -Path $link -Target $shared | Out-Null
  Install-Old 'old32.exe' "/S /D=$link" $link
  # Other people's files, two of them under names the removal list knows.
  foreach ($name in 'their-notes.txt', 'Newtonsoft.Json.dll', 'Welcome.txt', 'runtimes\their-file.txt') {
    Set-Content -LiteralPath (Join-Path $shared $name) -Value 'somebody else''s'
  }
  $before = Get-TreeText $shared
  Install-New
  Test-Fact 'every file in the shared folder survives, by hash' ($before -eq (Get-TreeText $shared)) "$shared, $(@(Get-Names $shared).Count) files"
  Test-Installed "$pf64\JJFlexRadio"
}

function Test-Old32NoUninstallerCase {
  $dir = "$pf32\JJFlexRadio"
  Install-Old 'old32.exe' '/S' $dir
  Remove-Item -LiteralPath (Join-Path $dir 'uninstall.exe') -Force
  $before = Get-TreeText $dir
  Install-New -Expect '2'
  Test-Fact 'the old copy was not touched, by hash' ($before -eq (Get-TreeText $dir)) $dir
  Test-Fact 'nothing new was installed' (-not (Test-Path -LiteralPath "$pf64\JJFlexRadio")) "$pf64\JJFlexRadio"
  Test-Fact 'the registry still names the old folder' ((Get-InstallDir) -eq $dir) (Get-InstallDir)
}

function Test-Running64Case {
  $dir = "$pf64\JJFlexRadio"
  Install-New
  Confirm-Setup '4.3 is installed' (Test-Path -LiteralPath (Join-Path $dir 'jjflexible.exe')) $dir
  $p = Start-Process -FilePath (Join-Path $dir 'jjflexible.exe') -PassThru
  $null = $p.Handle
  Start-Sleep -Seconds 15
  Confirm-Setup '4.3 is running' (-not $p.HasExited) ([Boxes]::Of($p.Id, $false) -join ' ; ')
  $before = Get-TreeText $dir

  $started = Get-Date
  Install-New -Expect '2'
  $waited = [int]((Get-Date) - $started).TotalSeconds
  Test-Fact 'it waited about 60 seconds before it stopped' ($waited -ge 55 -and $waited -le 120) "$waited seconds"
  Test-Fact 'nothing in the folder changed, by hash' ($before -eq (Get-TreeText $dir)) $dir

  Confirm-Setup '4.3 is still running' (-not $p.HasExited) "$($p.HasExited)"
  Install-New -Close $p
  Test-Installed $dir
}

function Test-Old64Case {
  New-Settings
  $before = Get-TreeText $settings
  Install-Old 'old64.exe' '/S' "$pf64\JJFlexRadio"
  Install-New
  Test-Installed "$pf64\JJFlexRadio"
  Test-Fact 'nothing went into the 32-bit Program Files' (-not (Test-Path -LiteralPath "$pf32\JJFlexRadio")) "$pf32\JJFlexRadio"
  Test-Fact 'the settings are identical, by hash' ($before -eq (Get-TreeText $settings)) $settings
}

function Test-Old64CustomCase {
  Install-Old 'old64.exe' '/S /D=C:\My Radio\JJ Flex' 'C:\My Radio\JJ Flex'
  Install-New
  Test-Installed 'C:\My Radio\JJ Flex'
  Test-Fact 'no second copy in Program Files' (-not (Test-Path -LiteralPath "$pf64\JJFlexRadio") -and -not (Test-Path -LiteralPath "$pf32\JJFlexRadio")) "$pf64 and $pf32"
}

function Test-BothCase {
  Install-Old 'old32.exe' '/S' "$pf32\JJFlexRadio"
  Install-Old 'old64.exe' '/S' "$pf64\JJFlexRadio"
  Install-New
  Test-Installed "$pf64\JJFlexRadio"
  Test-Fact 'the old 32-bit folder is gone' (-not (Test-Path -LiteralPath "$pf32\JJFlexRadio")) "$pf32\JJFlexRadio"
}

function Test-Old32RunningCase {
  Install-Old 'old32.exe' '/S' "$pf32\JJFlexRadio"
  $before = Get-TreeText "$pf32\JJFlexRadio"
  $p = Start-Process -FilePath "$pf32\JJFlexRadio\JJFlexRadio.exe" -PassThru
  Start-Sleep -Seconds 5
  Confirm-Setup 'the old program is running' (-not $p.HasExited) ([Boxes]::Of($p.Id, $false) -join ' ; ')
  Install-New -Expect '2'
  Test-Fact 'the running old copy was not touched' ($before -eq (Get-TreeText "$pf32\JJFlexRadio")) "$pf32\JJFlexRadio"
  Test-Fact 'nothing new was installed' (-not (Test-Path -LiteralPath "$pf64\JJFlexRadio\jjflexible.exe")) "$pf64\JJFlexRadio"
  if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit(10000) | Out-Null }
  Start-Sleep -Seconds 1
  Install-New
  Test-Installed "$pf64\JJFlexRadio"
  Test-Fact 'once closed, the old 32-bit folder is gone' (-not (Test-Path -LiteralPath "$pf32\JJFlexRadio")) "$pf32\JJFlexRadio"
}

try {
  Set-Content -LiteralPath $results -Encoding UTF8 -Value ('Installer tests in Windows Sandbox, ' + (Get-Date -Format 'yyyy-MM-dd HH:mm') +
    ', Windows build ' + [Environment]::OSVersion.Version.Build)
  Get-Content -LiteralPath (Join-Path $in 'inputs.txt') | ForEach-Object { Write-Line $_ }
  $me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
  Confirm-Setup 'running as administrator, or every install would stop at a prompt' $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) $env:USERNAME
  # The app speaks and plays sounds, and the sandbox plays them on the real
  # computer's speakers. With Windows Audio stopped there is nothing to hear.
  Stop-Service -Name Audiosrv -Force
  Confirm-Setup 'Windows Audio is stopped, so the sandbox can make no noise' ((Get-Service Audiosrv).Status -eq 'Stopped') "$((Get-Service Audiosrv).Status)"

  # Smart App Control is on in a new sandbox and blocks every program that is not
  # signed, ours included, so nothing could be tested (2026-12-25). It is turned
  # off here, inside the sandbox, which is thrown away when it closes. The check
  # at the top of this script is what keeps this line off a real computer.
  $policy = 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy'
  $was = (Get-ItemProperty -LiteralPath $policy).VerifiedAndReputablePolicyState
  if ($was -ne 0) {
    Set-ItemProperty -LiteralPath $policy -Name VerifiedAndReputablePolicyState -Value 0 -Type DWord
    $said = & "$env:SystemRoot\System32\CiTool.exe" --refresh -json 2>&1 | Out-String
    Start-Sleep -Seconds 5
    Write-Line "NOTE  [setup]  Smart App Control in the sandbox was $was (0 off, 1 on, 2 evaluation) and is now $((Get-ItemProperty -LiteralPath $policy).VerifiedAndReputablePolicyState). CiTool said: $($said.Trim())"
  }
  else { Write-Line 'NOTE  [setup]  Smart App Control was already off in the sandbox' }

  foreach ($name in $Case -split ',') {
    $script:current = $name
    try {
      Clear-Machine
      switch ($name) {
        'Clean' { Test-CleanCase }
        'Stranger' { Test-StrangerCase }
        'Old32' { Test-Old32Case }
        'Old32Stranger' { Test-Old32StrangerCase }
        'Old32Other' { Test-Old32OtherCase }
        'Old32Junction' { Test-Old32JunctionCase }
        'Old32NoUninstaller' { Test-Old32NoUninstallerCase }
        'Running64' { Test-Running64Case }
        'Old64' { Test-Old64Case }
        'Old64Custom' { Test-Old64CustomCase }
        'Both' { Test-BothCase }
        'Old32Running' { Test-Old32RunningCase }
        default { throw "no such case: $name" }
      }
    }
    catch { Write-Line "FAIL  [$name]  the case ran to its end  Saw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)" }
  }
}
catch { Write-Line "FAIL  [setup]  Saw: $($_.Exception.Message)" }
finally {
  Write-Line 'DONE'
  Start-Sleep -Seconds 2
  # Closes the sandbox and gives the screen back.
  & "$env:SystemRoot\System32\shutdown.exe" /s /t 0
}
