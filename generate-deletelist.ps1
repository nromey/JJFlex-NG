#requires -Version 5.1
<#
Sprint 29 Track J — generate deleteList.txt for the NSIS uninstaller.

Walks the publish output directory and emits:
  - one `Delete "$INSTDIR\<rel-path>"` line per file (recursive)
  - one plain `RMDir "$INSTDIR\<rel-path>"` line per subdirectory, deepest first

Self-contained .NET 10 publishes 13 satellite-resource subdirs (cs/, de/, ...),
plus runtimes/, help/, Resources/, etc. The Delete and RMDir lines mirror what
the installer's `File /r` actually drops into the install root, so the
uninstaller cleans up any subfolder the publish happened to add without us
having to hardcode the list per architecture.

THE UNINSTALLER DELETES ONLY WHAT WE INSTALLED (#1506, from Codex's check,
2026-12-24). Until 4.3 the subfolders went with `RMDir /r`, contents and all, and
the .pdb files with a wildcard, so a file of the operator's own in one of our
folders went too. A plain RMDir succeeds only on an empty folder. The price is
accepted: something an older version left in one of our folders, and that this
list does not name, now stays behind with its folder.

Output is ASCII without a BOM — NSIS !include is sensitive to BOM bytes.

Sprint 30 Track D — the two scripts now agree about what shipped. This walk used
to emit Delete lines for .pdb, .xml and runPgm.bat, which `install template.nsi`
excludes from `File /r` and therefore never installs. NSIS no-ops on a missing
file so nothing broke, but a delete list naming files the installer never wrote
cannot be read as evidence of what an install contains — and this list is the
only machine-readable answer to "what did we ship".

The exclusions are a parameter, defaulted to match the .nsi's
`File /r /x "*.pdb" /x "*.xml" /x "runPgm.bat"`. If that line changes, change
this default with it. Note which direction of mismatch actually costs something:
this list skipping a file the installer DOES ship leaves that file behind at
uninstall. The reverse — the state we are leaving — is only untidy.

Files earlier releases shipped and this one does not are swept separately at the
bottom, so upgraded machines still get cleaned. Excluding a pattern from the walk
must not silently stop removing yesterday's copy of it.

Usage:
  generate-deletelist.ps1 -OutputDir <publish-root> -OutFile <deletelist.txt>
#>

param(
  [Parameter(Mandatory = $true)] [string] $OutputDir,
  [Parameter(Mandatory = $true)] [string] $OutFile,
  # Mirrors install template.nsi's File /r exclusions. Keep in step with it.
  [string[]] $ExcludePatterns = @('*.pdb', '*.xml', 'runPgm.bat')
)

$ErrorActionPreference = 'Stop'

$root = (Resolve-Path -LiteralPath $OutputDir).Path
$rootLen = $root.Length + 1

$lines = New-Object System.Collections.Generic.List[string]
$skipped = 0

Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object {
  $name = $_.Name
  foreach ($pattern in $ExcludePatterns) {
    if ($name -like $pattern) { $script:skipped++; return }
  }
  $rel = $_.FullName.Substring($rootLen)
  $lines.Add('Delete "$INSTDIR\' + $rel + '"')
}

# Longest path first puts every folder before the one that holds it.
Get-ChildItem -LiteralPath $root -Recurse -Directory |
  ForEach-Object { $_.FullName.Substring($rootLen) } |
  Sort-Object @{ Expression = 'Length'; Descending = $true }, @{ Expression = { $_ } } |
  ForEach-Object { $lines.Add('RMDir "$INSTDIR\' + $_ + '"') }

# --- Legacy sweep -----------------------------------------------------------
# Litter shipped by EARLIER installers and no longer present in the publish
# output, so the walk above can never name it. Without these lines an upgraded
# machine keeps them forever, and after uninstall the install root is left
# non-empty, which makes the deliberate `RMDir "$INSTDIR"` (no /r, so it only
# succeeds when empty) fail and leave the folder behind.
#
# Everything is named, never wildcarded: a pattern in an install root eventually
# eats something that is not ours. The .pdb names were read out of the archived
# installers, 1.2.1 to 4.1.16.44.
#
# The Tolk-era speech natives (#541) are the case this sweep exists for, and
# the one with teeth. Tolk went away in 4d71fc20 (2026-08-17) and Radios.csproj
# stopped copying any screen-reader native to the app root, but Tolk and its
# five bridge DLLs sat in the build trees from 2026-02-22 until Sprint 45 and
# were walked into every generated list in between — the committed deleteList
# still names four of them — so they are on installed machines now, and
# dropping them from our output alone would only stop shipping NEW ones.
# Both architectures are listed unconditionally: this script does not know
# which arch it is generating for, and a Delete of an absent file is a no-op.
#
# Leaving them behind is not merely untidy the way a stray .xml is. The
# `nvdaControllerClient64.dll` we shipped is the PRE-2024.1 client: it exports
# nvdaController_brailleMessage, cancelSpeech, speakText and testIfRunning, and
# NOT speakSsml. Windows resolves an unqualified LoadLibrary against the exe's
# own directory first, so the day anything P/Invokes that name (#521) the
# loader finds this fossil beside jjflexible.exe and the call fails at RUN time
# with a missing entry point — never at build time, on exactly the machines we
# cannot see. Sweeping it is what defuses that, not the build-tree cleanup.
$lines.Add('')
$lines.Add('; Litter from earlier releases (see generate-deletelist.ps1).')
foreach ($name in @(
    'adif', 'DotNetZip', 'escapes', 'Flex.UiWpfFramework', 'FlexLib', 'HamBands',
    'HamQTHLookup', 'JJArclusterLib', 'JJCountriesDB', 'JJFlexControl', 'JJFlexRadio', 'JJLogIO',
    'JJLogLib', 'JJMinimalTelnet', 'JJPortaudio', 'JJTrace', 'JJW2WattMeter', 'MsgLib',
    'POpusCodec', 'PortAudioSharp', 'RadioBoxes', 'Radios', 'skcc', 'Util',
    'Vita')) {
  $lines.Add('Delete "$INSTDIR\' + $name + '.pdb"')
}
$lines.Add('Delete "$INSTDIR\JJLogIO.xml"')
$lines.Add('Delete "$INSTDIR\JJTrace.xml"')
$lines.Add('Delete "$INSTDIR\runPgm.bat"')
$lines.Add('Delete "$INSTDIR\Tolk.dll"')
$lines.Add('Delete "$INSTDIR\nvdaControllerClient64.dll"')
$lines.Add('Delete "$INSTDIR\nvdaControllerClient32.dll"')
$lines.Add('Delete "$INSTDIR\SAAPI64.dll"')
$lines.Add('Delete "$INSTDIR\SAAPI32.dll"')
$lines.Add('Delete "$INSTDIR\dolapi32.dll"')

# Write ASCII without BOM — NSIS chokes on BOMs inside !included files.
[System.IO.File]::WriteAllLines($OutFile, $lines, [System.Text.UTF8Encoding]::new($false))

Write-Host ('Wrote ' + $lines.Count + ' lines to ' + $OutFile +
            ' (' + $skipped + ' files skipped as not-installed)')
