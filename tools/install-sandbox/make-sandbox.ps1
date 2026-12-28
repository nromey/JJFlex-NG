#requires -Version 5.1
<#
Prepares a Windows Sandbox run that tests the installer (#1506, #1522). It
copies files and writes one .wsb; it starts nothing. Opening the .wsb is a
separate, deliberate act: a sandbox window takes the screen and the keyboard, so
whoever sits at this computer is told first. It closes itself when it is done.

The sandbox gets no network, no microphone, the installers read only, and one
writable folder, where run-inside.ps1 leaves results.txt.

  make-sandbox.ps1 -Folder <new empty folder> -New <4.3 installer>
                   -NewOutput <the Release output folder it was packaged from>
                   -Old32 <4.1.16.44 x86 installer> -Old64 <4.1.16.44 x64 installer>
                   [-HelperClient <jjflex-wdsp-client.exe>] [-Case Clean,Old32,...]

-Folder must be outside every repository, and the script refuses one inside a git
tree: the results and the installers are not for committing. -HelperClient is the helper's own
measurement client, from the build folder the shipped helper came from; without
it "the helper answers" is reported as NOT CHECKED.

The files 4.3 must install, with their hashes, are listed from -NewOutput into the
read-only input folder, so the script inside compares an installation with a list
the installer did not write. The output must be the one the installer was packaged
from: rebuild both together.

Exit codes: 0 written; 1 something named here is missing, or the folder is not
empty or is inside a git tree, or the output is not the installer's.
#>
param(
  [Parameter(Mandatory = $true)] [string] $Folder,
  [Parameter(Mandatory = $true)] [string] $New,
  [Parameter(Mandatory = $true)] [string] $NewOutput,
  [Parameter(Mandatory = $true)] [string] $Old32,
  [Parameter(Mandatory = $true)] [string] $Old64,
  [string] $HelperClient = '',
  # One comma-separated string, so it also works through powershell -File.
  [string] $Case = 'Clean,Stranger,Old32,Old32Stranger,Old32Other,Old32Junction,Old32NoUninstaller,Old64,Old64Custom,Both,Old32Running,Running64'
)
$ErrorActionPreference = 'Stop'

$known = 'Clean', 'Stranger', 'Old32', 'Old32Stranger', 'Old32Other', 'Old32Junction', 'Old32NoUninstaller', 'Old64', 'Old64Custom', 'Both', 'Old32Running', 'Running64'
foreach ($name in $Case -split ',') {
  if ($known -notcontains $name) { Write-Host "ERROR: no such case: $name. The cases are: $($known -join ', ')"; exit 1 }
}
# Not Get-FileHash: Windows PowerShell started from PowerShell 7 can fail to find it.
function Get-Sha([string] $Path) {
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite, Delete')
  try { return ([BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
  finally { $stream.Dispose(); $sha.Dispose() }
}

# What the installer puts in place: every file of the output except the patterns
# the template's own File /r line leaves out. The first line is the count, so a
# list that was cut short shows. One "sha256  path" line each.
function Get-ExpectedFiles([string] $Output, [string] $Template) {
  $line = @([System.IO.File]::ReadAllLines($Template) | Where-Object { $_ -match '^\s*File /r ' })
  if ($line.Count -ne 1) { throw "expected one File /r line in $Template, found $($line.Count)" }
  $left = @([regex]::Matches($line[0], '/x "([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
  $root = (Resolve-Path -LiteralPath $Output).ProviderPath.TrimEnd('\')
  $files = @(Get-ChildItem -LiteralPath $root -Recurse -File | Where-Object { $name = $_.Name; -not ($left | Where-Object { $name -like $_ }) } |
    Sort-Object FullName | ForEach-Object {
      (Get-Sha $_.FullName) + '  ' + $_.FullName.Substring($root.Length + 1)
    })
  return @("count $($files.Count)") + $files
}

$copies = [ordered]@{ 'new.exe' = $New; 'old32.exe' = $Old32; 'old64.exe' = $Old64 }
if ($HelperClient) { $copies['jjflex-wdsp-client.exe'] = $HelperClient }
foreach ($source in $copies.Values) {
  if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { Write-Host "ERROR: no such file: $source"; exit 1 }
}
if ((Test-Path -LiteralPath $Folder) -and (Get-ChildItem -LiteralPath $Folder -Force)) {
  Write-Host "ERROR: $Folder is not empty. Old results there could be read as this run's."; exit 1
}

for ($up = [System.IO.Path]::GetFullPath($Folder); $up; $up = [System.IO.Path]::GetDirectoryName($up)) {
  if (Test-Path -LiteralPath (Join-Path $up '.git')) { Write-Host "ERROR: $Folder is inside a git tree, $up"; exit 1 }
}

$built = Join-Path $NewOutput 'jjflexible.exe'
if (-not (Test-Path -LiteralPath $built)) { Write-Host "ERROR: no jjflexible.exe in $NewOutput"; exit 1 }
$versions = @($New, $built | ForEach-Object { [System.Diagnostics.FileVersionInfo]::GetVersionInfo($_).FileVersion.Trim() })
if ($versions[0] -ne $versions[1]) { Write-Host "ERROR: the installer is $($versions[0]) and the output is $($versions[1])"; exit 1 }
$expected = @(Get-ExpectedFiles $NewOutput (Join-Path $PSScriptRoot '..\..\install template.nsi'))
if ($expected.Count -lt 300) { Write-Host "ERROR: only $($expected.Count - 1) files in $NewOutput; an installation has over 300"; exit 1 }

$in = (New-Item -ItemType Directory -Force -Path (Join-Path $Folder 'in')).FullName
$out = (New-Item -ItemType Directory -Force -Path (Join-Path $Folder 'out')).FullName
$manifest = foreach ($name in $copies.Keys) {
  Copy-Item -LiteralPath $copies[$name] -Destination (Join-Path $in $name)
  '{0}  {1}  from {2}' -f (Get-Sha (Join-Path $in $name)), $name, $copies[$name]
}
$manifest | Set-Content -LiteralPath (Join-Path $in 'inputs.txt') -Encoding ASCII
$expected | Set-Content -LiteralPath (Join-Path $in 'expected-files.txt') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'run-inside.ps1') -Destination $in

# -NoExit below: a run that refuses to start writes no results, so its reason must
# stay on the sandbox's screen. A run that finishes shuts the sandbox down anyway.
$hostIn = [System.Security.SecurityElement]::Escape($in)
$hostOut = [System.Security.SecurityElement]::Escape($out)
$wsb = Join-Path $Folder 'install-test.wsb'
@"
<Configuration>
  <Networking>Disable</Networking>
  <VGpu>Disable</VGpu>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <PrinterRedirection>Disable</PrinterRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$hostIn</HostFolder>
      <SandboxFolder>C:\jjf-in</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$hostOut</HostFolder>
      <SandboxFolder>C:\jjf-out</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoExit -NoProfile -ExecutionPolicy Bypass -File C:\jjf-in\run-inside.ps1 -Case $Case</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $wsb -Encoding ASCII

Write-Host "Written: $wsb"
Write-Host "Results will be in: $(Join-Path $out 'results.txt') (its last line is DONE when the run finished)"
Write-Host 'Nothing was started. Opening the .wsb takes the screen and the keyboard.'
exit 0
