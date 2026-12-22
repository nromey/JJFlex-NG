param(
    [Parameter(Mandatory=$true)] [string] $ProjectRoot,
    [Parameter(Mandatory=$true)] [string] $Version,
    [Parameter(Mandatory=$true)] [string[]] $Archs,
    [switch] $Release,
    # Where the publish lands. Defaults to the real NAS; a scratch folder
    # exercises the script without touching it. Every write below derives
    # from this one path.
    [string] $NasRoot = '\\nas.macaw-jazz.ts.net\jjflex'
)

$ErrorActionPreference = 'Stop'

# `powershell -File` hands "-Archs x64,x86" over as ONE string, "x64,x86",
# and binds it as a one-element array. Every run of build-installers.bat in
# "both" mode then looked for an installer named "..._x64,x86.exe", found
# none, and published nothing while saying it had (#323). Split here, so
# every way of calling the script means the same.
$Archs = @($Archs | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$nas         = $NasRoot
$stable      = Join-Path $nas 'stable'
$archive     = Join-Path $nas 'stable\archive'
$historical  = Join-Path $nas 'historical'
# Timestamped installers now live under historical\<ver>\installers\ (no
# separate flat nightly\ folder — one history tree per version).

$mode = if ($Release) { 'RELEASE' } else { 'DAILY' }

Write-Host ""
Write-Host "============================================"
Write-Host "NAS publish ($mode): $Version"
Write-Host "Target: $nas"
Write-Host "============================================"

if (-not (Test-Path $nas)) {
    Write-Warning "NAS not reachable at $nas -- NOTHING WAS PUBLISHED."
    Write-Warning "(Check: Tailscale up? cached creds for this session?)"
    # Non-zero: a publish that did not happen must not read as one that did.
    exit 2
}

foreach ($dir in @($stable, $archive, $historical)) {
    if (-not (Test-Path $dir)) {
        New-Item -Path $dir -ItemType Directory -Force | Out-Null
    }
}

$stamp = Get-Date -Format 'yyyyMMdd_HHmm'
$dateTag = Get-Date -Format 'yyyyMMdd'

$published = @()
$missing = @()

foreach ($arch in $Archs) {
    $srcName     = "Setup JJFlex_${Version}_${arch}.exe"
    $srcPath     = Join-Path $ProjectRoot $srcName

    if (-not (Test-Path $srcPath)) {
        Write-Warning "[$arch] Installer not found at $srcPath -- NOT PUBLISHED."
        $missing += $arch
        continue
    }

    Write-Host ""
    Write-Host "[$arch] $srcName"

    # --- Historical: everything for this version lives under historical\<ver>\ ---
    #   <ver>\<arch>\        exe + pdb (same-version rebuilds overwrite)
    #   <ver>\installers\    timestamped installer (keeps every build)
    $histDir = Join-Path $historical "$Version\$arch"
    $instDir = Join-Path $historical "$Version\installers"
    foreach ($d in @($histDir, $instDir)) {
        if (-not (Test-Path $d)) { New-Item -Path $d -ItemType Directory -Force | Out-Null }
    }

    $installerName = "Setup JJFlex_${Version}_${stamp}_${arch}.exe"
    Copy-Item -Path $srcPath -Destination (Join-Path $instDir $installerName) -Force
    Write-Host "  installer : $installerName -> $Version\installers\"

    # The output folder is asked of MSBuild (the project's own OutputPath), never
    # typed here, so a framework move changes nothing in this script (#1271).
    $outRel = & dotnet msbuild (Join-Path $ProjectRoot 'JJFlexRadio.vbproj') -getProperty:OutputPath '-p:Configuration=Release' "-p:Platform=$arch" -nodeReuse:false 2>$null |
        Select-Object -Last 1
    if (-not $outRel -or -not $outRel.Trim()) {
        Write-Warning "[$arch] could not ask MSBuild for the Release output folder -- exe and pdb NOT PUBLISHED."
        $missing += $arch
        continue
    }
    $binDir = Join-Path $ProjectRoot $outRel.Trim()
    # The shipped executable is jjflexible.exe from 4.2.x on. Versions archived
    # before the rename keep JJFlexRadio.exe/.pdb under their own version
    # folders — this script only ever writes the current build.
    $exe = Join-Path $binDir 'jjflexible.exe'
    $pdb = Join-Path $binDir 'jjflexible.pdb'

    if (Test-Path $exe) {
        Copy-Item -Path $exe -Destination $histDir -Force
        Write-Host "  historical: jjflexible.exe -> $Version\$arch\"
    } else {
        Write-Warning "  [$arch] exe not found at $exe"
    }
    if (Test-Path $pdb) {
        Copy-Item -Path $pdb -Destination $histDir -Force
        Write-Host "  historical: jjflexible.pdb -> $Version\$arch\"
    } else {
        Write-Warning "  [$arch] pdb not found (crashes for this build will not symbolicate)"
    }

    # --- Release-only: promote to stable\, archive prior non-matching stables ---
    if ($Release) {
        $olderInArch = Get-ChildItem -Path $stable -Filter "Setup JJFlex_*_${arch}.exe" -File -ErrorAction SilentlyContinue |
                       Where-Object { $_.Name -ne $srcName }
        foreach ($old in $olderInArch) {
            $dest = Join-Path $archive $old.Name
            Move-Item -Path $old.FullName -Destination $dest -Force
            Write-Host "  archived  : $($old.Name)"
        }
        $stableDest = Join-Path $stable $srcName
        Copy-Item -Path $srcPath -Destination $stableDest -Force
        Write-Host "  stable    : $srcName"
    }

    $published += $arch
}

Write-Host ""
if ($missing.Count -gt 0) {
    # A publish step that cannot find what it was asked to publish fails,
    # and names what it could not find. It printed "Publish complete" here
    # for four months while publishing nothing (#323).
    $got = if ($published.Count -gt 0) { $published -join ', ' } else { 'nothing' }
    Write-Warning ("PUBLISH INCOMPLETE: asked for " + ($Archs -join ', ') + "; published " + $got + "; NOT published: " + ($missing -join ', ') + ".")
    Write-Host "============================================"
    exit 1
}
Write-Host ("Published: " + ($published -join ', ') + ".")
if ($Release) {
    Write-Host "Publish complete (RELEASE). historical\$Version\ and stable\ updated."
    Write-Host "Dropbox stable promotion is a separate step; run the dropbox publish"
    Write-Host "command at end-of-day (or explicitly for a release cut)."
} else {
    Write-Host "Publish complete (DAILY). historical\$Version\ updated; Dropbox NOT touched."
    Write-Host "At end of day, say 'done developing' and I'll promote the latest"
    Write-Host "daily to Dropbox (one notification, replaces prior daily)."
}
Write-Host "============================================"
