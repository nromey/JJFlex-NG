#requires -Version 5.1
<#
Prepares a Windows Sandbox run that tests the installer (#1506, #1522). It
copies files and writes one .wsb; it starts nothing. Opening the .wsb is a
separate, deliberate act: a sandbox window takes the screen and the keyboard, so
whoever sits at this computer is told first. It closes itself when it is done.

The sandbox gets no network, no microphone, the installers read only, and one
writable folder, where run-inside.ps1 leaves results.txt.

  make-sandbox.ps1 -Folder <new empty folder> -New <4.3 installer>
                   -Old32 <4.1.16.44 x86 installer> -Old64 <4.1.16.44 x64 installer>
                   [-HelperClient <jjflex-wdsp-client.exe>] [-Case Clean,Old32,...]

-Folder must be outside every repository, and the script refuses one inside a git
tree: the results and the installers are not for committing. -HelperClient is the helper's own
measurement client, from the build folder the shipped helper came from; without
it "the helper answers" is reported as NOT CHECKED.

Exit codes: 0 written; 1 something named here is missing, or the folder is not
empty or is inside a git tree.
#>
param(
  [Parameter(Mandatory = $true)] [string] $Folder,
  [Parameter(Mandatory = $true)] [string] $New,
  [Parameter(Mandatory = $true)] [string] $Old32,
  [Parameter(Mandatory = $true)] [string] $Old64,
  [string] $HelperClient = '',
  # One comma-separated string, so it also works through powershell -File.
  [string] $Case = 'Clean,Stranger,Old32,Old32Stranger,Old32Other,Old64,Old64Custom,Both,Old32Running,Running64'
)
$ErrorActionPreference = 'Stop'

$known = 'Clean', 'Stranger', 'Old32', 'Old32Stranger', 'Old32Other', 'Old64', 'Old64Custom', 'Both', 'Old32Running', 'Running64'
foreach ($name in $Case -split ',') {
  if ($known -notcontains $name) { Write-Host "ERROR: no such case: $name. The cases are: $($known -join ', ')"; exit 1 }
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

$in = (New-Item -ItemType Directory -Force -Path (Join-Path $Folder 'in')).FullName
$out = (New-Item -ItemType Directory -Force -Path (Join-Path $Folder 'out')).FullName
$manifest = foreach ($name in $copies.Keys) {
  Copy-Item -LiteralPath $copies[$name] -Destination (Join-Path $in $name)
  '{0}  {1}  from {2}' -f (Get-FileHash -LiteralPath (Join-Path $in $name) -Algorithm SHA256).Hash.ToLowerInvariant(), $name, $copies[$name]
}
$manifest | Set-Content -LiteralPath (Join-Path $in 'inputs.txt') -Encoding ASCII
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
