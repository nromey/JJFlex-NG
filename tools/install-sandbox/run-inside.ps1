#requires -Version 5.1
<#
The installer's tests, run INSIDE Windows Sandbox by make-sandbox.ps1's .wsb
(#1506, #1522). It installs, uninstalls and deletes program folders, so it
refuses to run anywhere but in the sandbox. NEVER RUN IT BY HAND ON A REAL
COMPUTER, not even to see it refuse.

One line per check in results.txt: PASS, FAIL or NOT CHECKED, the case, what was
expected, and what was seen. The last line is DONE; a file without it is a run
that did not finish.

The cases, each from a cleared machine:
  Clean         4.3 on a clean Windows: files, helper, start, uninstall.
  Old32         32-bit 4.1.16.44, then 4.3: the old folder is gone, the settings
                are identical, one uninstall entry, shortcuts to the new program.
  Old64         64-bit 4.1.16.44 in its usual folder, then 4.3 on top.
  Old64Custom   the same in a folder of the operator's own, with spaces.
  Both          32-bit, then 64-bit, then 4.3: both dealt with.
  Old32Running  32-bit copy running while 4.3 installs silently: it stops, and
                nothing of the old copy is touched. Then closed, and it installs.

What this cannot show: the message boxes. Every install here is silent, and a
silent install shows none (that itself is checked). And 4.1.16.44 needs a .NET
this clean Windows does not have, so "running" is its program held open by its
own "install .NET" box; the program file is locked all the same.
#>
param([string] $Case = 'Clean,Old32,Old64,Old64Custom,Both,Old32Running')

$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $env:USERPROFILE -ne 'C:\Users\WDAGUtilityAccount' -or
    -not (Test-Path 'C:\jjf-in\inputs.txt') -or -not (Test-Path 'C:\jjf-out')) {
  Write-Host 'This script deletes program folders and settings. It runs in Windows Sandbox only.'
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
# no /SD), so -CloseBoxes answers it. Every window seen is returned.
function Invoke-Installer([string] $Name, [string] $Arguments = '/S', [switch] $CloseBoxes, [int] $Seconds = 300) {
  $p = Start-Process -FilePath (Join-Path $in $Name) -ArgumentList $Arguments -PassThru
  $null = $p.Handle   # or ExitCode is empty in Windows PowerShell
  $seen = @{}
  $until = (Get-Date).AddSeconds($Seconds)
  while (-not $p.HasExited -and (Get-Date) -lt $until) {
    foreach ($w in [Boxes]::Of($p.Id, [bool] $CloseBoxes)) { $seen[$w] = $true }
    Start-Sleep -Milliseconds 200
  }
  if (-not $p.HasExited) { $p.Kill(); return [pscustomobject]@{ Exit = 'timed out'; Windows = @($seen.Keys) } }
  return [pscustomobject]@{ Exit = $p.ExitCode; Windows = @($seen.Keys) }
}

function Get-TreeText([string] $Path) {
  if (-not (Test-Path -LiteralPath $Path)) { return '(no folder)' }
  $lines = Get-ChildItem -LiteralPath $Path -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
    '{0} {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash, $_.FullName.Substring($Path.Length)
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

# The state 4.3 must leave, whatever was there before.
function Test-Installed([string] $Folder) {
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
  Test-Fact "set up: $Name installed to $Folder" (Test-Path -LiteralPath (Join-Path $Folder 'JJFlexRadio.exe')) ("exit $($r.Exit); windows: " + ($r.Windows -join ' ; '))
}

function Install-New([string] $Expect = '0') {
  $r = Invoke-Installer 'new.exe' '/S'
  Test-Fact "4.3's silent install ends with exit code $Expect" ("$($r.Exit)" -eq $Expect) "$($r.Exit)"
  Test-Fact '4.3''s silent install shows no window' ($r.Windows.Count -eq 0) ($r.Windows -join ' ; ')
}

function Clear-Machine {
  Get-Process -Name 'jjflexible', 'JJFlexRadio', 'jjflex-wdsp-helper' -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 1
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

function Test-CleanCase {
  $dir = "$pf64\JJFlexRadio"
  Test-Fact 'set up: no .NET is installed here' (-not (Test-Path "$pf64\dotnet\shared")) "$pf64\dotnet"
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
  Test-Fact 'the app wrote its trace, so its own code ran' (Test-Path -LiteralPath $trace) $trace
  if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit(10000) | Out-Null }
  Start-Sleep -Seconds 2
  if (Test-Path -LiteralPath $trace) { Copy-Item -LiteralPath $trace -Destination 'C:\jjf-out\Clean-trace.txt' }

  $before = Get-TreeText $settings
  Start-Process -FilePath (Join-Path $dir 'uninstall.exe') -ArgumentList '/S' -Wait
  # The uninstaller copies itself away and returns at once.
  $until = (Get-Date).AddSeconds(90)
  while ((Test-Path -LiteralPath $dir) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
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
  Test-Fact 'set up: the old program is running' (-not $p.HasExited) ([Boxes]::Of($p.Id, $false) -join ' ; ')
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
  Test-Fact 'running as administrator, or every install would stop at a prompt' $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) $env:USERNAME
  # The app speaks and plays sounds, and the sandbox plays them on the real
  # computer's speakers. With Windows Audio stopped there is nothing to hear.
  Stop-Service -Name Audiosrv -Force
  Test-Fact 'set up: Windows Audio is stopped' ((Get-Service Audiosrv).Status -eq 'Stopped') "$((Get-Service Audiosrv).Status)"
  if ((Get-Service Audiosrv).Status -ne 'Stopped') { throw 'the sandbox can make noise; nothing was run' }

  foreach ($name in $Case -split ',') {
    $script:current = $name
    try {
      Clear-Machine
      switch ($name) {
        'Clean' { Test-CleanCase }
        'Old32' { Test-Old32Case }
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
