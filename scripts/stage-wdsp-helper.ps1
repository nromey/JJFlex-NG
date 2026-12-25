#requires -Version 5.1
<#
Puts the WDSP helper beside the other native files, and checks that a build
really carries it (#1522).

The helper is GPL-2.0-or-later and lives in its own public repository. It is
never committed here: .gitignore keeps jjflex-wdsp-helper.* out, and this script
copies it in at build time. What we ship must be the exact public source, so the
script refuses rather than stage a helper nobody else could rebuild.

  -Mode Stage   before a build. Copies the helper's x64 Release build and its
                notices into runtimes\win-x64\native\, after checking that
                  - the exe reports the pinned commit,
                  - the helper's tree is clean,
                  - the pinned commit is on the origin/main of the repository
                    the pin names.
  -Mode Check   at package time, on a build's output folder. Checks that every
                staged file is there, that it was staged for the pin this tree
                has now, and that the exe is the one that was staged.

The pin is runtimes\win-x64\native\wdsp-helper-pin.txt.

HOW THE COMMIT IS READ. The helper's build puts one string, from `git describe`,
in both its handshake and its version resource (src\version.h.in and
version.rc.in, filled by one CMake run). The resource is read here, so nothing is
started. What the string cannot show: it is taken when the build is configured,
so files changed after that and changed back leave no mark.

origin/main is this computer's record of the last push or fetch; the script
makes no network call.

EXIT CODES
  0  staged, or the output is right
  1  the pin or this script's own files cannot be read
  2  the helper's repository or its x64 Release build is not there
  3  the built helper does not report the pinned commit
  4  the helper's tree has uncommitted changes
  5  the pinned commit is not on the public repository's main
  6  a copy or a notice failed
  7  Check: a staged file is missing from the output
  8  Check: the staged helper is not the pinned one

Usage:
  stage-wdsp-helper.ps1 [-HelperRepo <folder>]
  stage-wdsp-helper.ps1 -Mode Check -OutputDir <build output>

The helper's repository is -HelperRepo, else the environment variable
JJFLEX_WDSP_HELPER_REPO, else jjflex-wdsp-helper beside this one.
#>
param(
  [ValidateSet('Stage', 'Check')] [string] $Mode = 'Stage',
  [string] $HelperRepo = '',
  [string] $OutputDir = '',
  [string] $NativeDir = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if (-not $NativeDir) { $NativeDir = Join-Path $root 'runtimes\win-x64\native' }
$pinFile = Join-Path $root 'runtimes\win-x64\native\wdsp-helper-pin.txt'
$noticeTemplate = Join-Path $PSScriptRoot 'wdsp-helper-source-notice.txt'

$exeName = 'jjflex-wdsp-helper.exe'
$sourceName = 'jjflex-wdsp-helper.SOURCE.txt'
# Our name = its path in the pinned commit.
$notices = [ordered]@{
  'jjflex-wdsp-helper.COPYING.txt'        = 'COPYING'
  'jjflex-wdsp-helper.FFTW-COPYRIGHT.txt' = 'third_party/fftw/COPYRIGHT'
  'jjflex-wdsp-helper.FFTW-AUTHORS.txt'   = 'third_party/fftw/AUTHORS'
}
# WDSP's own copyright notice and the LibriSpeech credit its voice models carry:
# the comments at the top of the model's source, up to the data.
$wdspNoticeName = 'jjflex-wdsp-helper.WDSP-NOTICE.txt'
$wdspNoticeSource = 'third_party/wdsp/nnr_model_0.c'
$allFiles = @($exeName, $sourceName, $wdspNoticeName) + @($notices.Keys)

function Stop-Refused([int] $Code, [string[]] $Lines) {
  Write-Host ''
  Write-Host ('ERROR: ' + $Lines[0])
  $Lines | Select-Object -Skip 1 | ForEach-Object { Write-Host ('  ' + $_) }
  exit $Code
}

function Get-HashText([string] $Path) {
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $stream = [System.IO.File]::OpenRead($Path)
  try { return ([BitConverter]::ToString($sha.ComputeHash($stream)) -replace '-', '').ToLowerInvariant() }
  finally { $stream.Dispose(); $sha.Dispose() }
}

$pin = @{}
if (Test-Path -LiteralPath $pinFile) {
  foreach ($line in [System.IO.File]::ReadAllLines($pinFile)) {
    if ($line -match '^\s*(repository|commit)\s*=\s*(\S+)\s*$') { $pin[$Matches[1]] = $Matches[2] }
  }
}
if ($pin['commit'] -notmatch '^[0-9a-f]{40}$' -or -not $pin['repository']) {
  Stop-Refused 1 @("the WDSP helper pin cannot be read: $pinFile", 'It must name repository= and a full 40-digit commit=.')
}

if ($Mode -eq 'Check') {
  if (-not $OutputDir -or -not (Test-Path -LiteralPath $OutputDir)) {
    Stop-Refused 1 @("no such build output folder: '$OutputDir'")
  }
  $folder = Join-Path $OutputDir 'runtimes\win-x64\native'
  $missing = @($allFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $folder $_)) })
  if ($missing.Count -gt 0) {
    Stop-Refused 7 @('the WDSP helper is not in this build.', ('Missing from ' + $folder + ': ' + ($missing -join ', ')),
      'Run scripts\stage-wdsp-helper.ps1, then build again.')
  }
  $facts = [System.IO.File]::ReadAllText((Join-Path $folder $sourceName))
  if ($facts -notmatch ('(?m)^Commit: ' + $pin['commit'] + '\s*$')) {
    Stop-Refused 8 @('the WDSP helper in this build was staged for another commit than the pin.', ('Pinned: ' + $pin['commit']),
      'Run scripts\stage-wdsp-helper.ps1, then build again.')
  }
  $actual = Get-HashText (Join-Path $folder $exeName)
  if ($facts -notmatch ('(?m)^SHA-256: ' + $actual + '\s*$')) {
    Stop-Refused 8 @('the WDSP helper in this build is not the file that was staged.', ('Its SHA-256 is ' + $actual),
      'Run scripts\stage-wdsp-helper.ps1, then build again.')
  }
  Write-Host ('WDSP helper: present, commit ' + $pin['commit'])
  exit 0
}

# --- Stage ------------------------------------------------------------------
if (-not (Test-Path -LiteralPath $noticeTemplate)) { Stop-Refused 1 @("missing: $noticeTemplate") }
if (-not $HelperRepo) { $HelperRepo = $env:JJFLEX_WDSP_HELPER_REPO }
if (-not $HelperRepo) { $HelperRepo = Join-Path (Split-Path -Parent $root) 'jjflex-wdsp-helper' }

# Windows PowerShell turns a native program's stderr into an error under 'Stop'.
function Invoke-HelperGit {
  $ErrorActionPreference = 'Continue'
  $out = & git -C $HelperRepo @args 2>$null
  return [pscustomobject]@{ Code = $LASTEXITCODE; Text = (@($out) -join "`n").Trim() }
}

$exe = Join-Path $HelperRepo "build\x64-Release\$exeName"
if (-not (Test-Path -LiteralPath $exe)) {
  Stop-Refused 2 @('the WDSP helper has not been built.', "Looked for $exe",
    'Clone the repository the pin names beside this one, check out the pinned commit, and run: build.cmd x64 Release')
}
if ((Invoke-HelperGit rev-parse --git-dir).Code -ne 0) { Stop-Refused 2 @("not a git repository: $HelperRepo") }

$status = Invoke-HelperGit status --porcelain
if ($status.Code -ne 0 -or $status.Text) {
  Stop-Refused 4 @('the WDSP helper''s repository has uncommitted changes.', "In $HelperRepo", $status.Text,
    'Commit or undo them, then rebuild the helper, so what ships is what is published.')
}

$stamp = ([System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion + '').Trim()
$built = if ($stamp) { Invoke-HelperGit rev-parse --verify --quiet ($stamp + '^{commit}') } else { $null }
if (-not $built -or $built.Code -ne 0 -or $built.Text -ne $pin['commit']) {
  Stop-Refused 3 @('the built WDSP helper is not the pinned one.', "It reports: '$stamp'", ('Pinned:     ' + $pin['commit']),
    'Check out the pinned commit in the helper''s repository and run: build.cmd x64 Release')
}

$origin = (Invoke-HelperGit remote get-url origin).Text -replace '\.git$', ''
$public = Invoke-HelperGit merge-base --is-ancestor $pin['commit'] refs/remotes/origin/main
if ($origin -ne $pin['repository'] -or $public.Code -ne 0) {
  Stop-Refused 5 @('the pinned WDSP helper commit is not on the public repository''s main.', ('Pinned: ' + $pin['commit']),
    ('Pinned repository: ' + $pin['repository']), "This folder's origin: $origin",
    'The helper is GPL: its source must be public before a build of it ships. Push main (or fetch, if it is already pushed).')
}

$zip = Join-Path ([System.IO.Path]::GetTempPath()) ('jjflex-wdsp-notices-' + [guid]::NewGuid().ToString('N') + '.zip')
try {
  $paths = @($notices.Values) + $wdspNoticeSource
  $archived = Invoke-HelperGit -c core.autocrlf=false archive --format=zip "--output=$zip" $pin['commit'] @paths
  if ($archived.Code -ne 0) { throw 'git could not read the notices from the pinned commit' }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $texts = @{}
  $archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
  try {
    foreach ($path in $paths) {
      $reader = New-Object System.IO.StreamReader($archive.GetEntry($path).Open())
      try { $texts[$path] = $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
  }
  finally { $archive.Dispose() }
  $model = $texts[$wdspNoticeSource]
  $end = $model.IndexOf('const unsigned char')
  if ($end -le 0 -or $model.IndexOf('TRAINING DATA ATTRIBUTION') -lt 0 -or $model.IndexOf('TRAINING DATA ATTRIBUTION') -gt $end) {
    throw "the notice at the top of $wdspNoticeSource is not where it was"
  }

  $utf8 = New-Object System.Text.UTF8Encoding($false)
  # Remove first: a failure below must not leave an old set that looks whole.
  $allFiles | ForEach-Object { Remove-Item -LiteralPath (Join-Path $NativeDir $_) -Force -ErrorAction SilentlyContinue }
  foreach ($name in $notices.Keys) { [System.IO.File]::WriteAllText((Join-Path $NativeDir $name), $texts[$notices[$name]], $utf8) }
  [System.IO.File]::WriteAllText((Join-Path $NativeDir $wdspNoticeName), $model.Substring(0, $end).TrimEnd() + "`r`n", $utf8)
  $target = Join-Path $NativeDir $exeName
  Copy-Item -LiteralPath $exe -Destination $target -Force
  # The build copies newer files only; a pin moved back is an older file.
  (Get-Item -LiteralPath $target).LastWriteTime = Get-Date
  $lines = @([System.IO.File]::ReadAllText($noticeTemplate).Trim(), '',
    ('Repository: ' + $pin['repository']), ('Commit: ' + $pin['commit']),
    ('Source: ' + $pin['repository'] + '/tree/' + $pin['commit']), ('SHA-256: ' + (Get-HashText $target)))
  # Last, because Check reads it as "this set was staged whole".
  [System.IO.File]::WriteAllText((Join-Path $NativeDir $sourceName), ($lines -join "`r`n") + "`r`n", $utf8)
}
catch {
  Remove-Item -LiteralPath (Join-Path $NativeDir $sourceName) -Force -ErrorAction SilentlyContinue
  Stop-Refused 6 @('staging the WDSP helper failed.', $_.Exception.Message)
}
finally { Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue }

Write-Host ('WDSP helper staged: commit ' + $pin['commit'])
exit 0
