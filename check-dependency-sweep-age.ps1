# check-dependency-sweep-age.ps1
#
# Says whether the weekly dependency and build tools sweep is due.
#
# Ruled by Noel 2026-11-23: every stable dependency release, every week
# (#867). Ruled again 2026-12-21, "without fail", because the weekly rule had
# not run once in four weeks: a cadence that depends on someone remembering it
# does not happen. So the seal asks this script instead, and the date answers.
#
# Each sweep writes one record, planning/dependency-sweep/YYYY-MM-DD.md, in
# JJFlex-private. The DATE IN THE FILE NAME is the sweep's date. The file's
# modification time is not used: editing an old record would make it look new.
#
#   & "C:\dev\JJFlex-NG\check-dependency-sweep-age.ps1"
#   & "C:\dev\JJFlex-NG\check-dependency-sweep-age.ps1" -MaxAgeDays 7
#
# Exit codes:
#   0  the newest sweep is within MaxAgeDays
#   1  the sweep is due: the newest record is older, or none exists yet
#   2  the sweep folder could not be found (nothing was measured)

param(
    [string]$SweepFolder = 'C:\dev\jjf-private\planning\dependency-sweep',
    [int]$MaxAgeDays = 7
)

if (-not (Test-Path -LiteralPath $SweepFolder -PathType Container)) {
    Write-Output "Dependency sweep: NOT MEASURED. The folder $SweepFolder was not found."
    exit 2
}

$records = Get-ChildItem -LiteralPath $SweepFolder -File |
    Where-Object { $_.Name -match '^(\d{4}-\d{2}-\d{2})\.md$' } |
    ForEach-Object {
        $d = [datetime]::MinValue
        if ([datetime]::TryParseExact($Matches[1], 'yyyy-MM-dd', $null, 'None', [ref]$d)) {
            [pscustomobject]@{ Name = $_.Name; Date = $d }
        }
    } |
    Sort-Object Date -Descending

$today = (Get-Date).Date

if (-not $records) {
    Write-Output "Dependency sweep: DUE. No sweep record exists yet in $SweepFolder (looked for YYYY-MM-DD.md)."
    Write-Output "Procedure: $SweepFolder\WEEKLY-SWEEP.md"
    exit 1
}

$newest = $records[0]
$age = ($today - $newest.Date).Days

if ($age -gt $MaxAgeDays) {
    Write-Output "Dependency sweep: DUE. The newest record is $($newest.Name), $age days old (limit $MaxAgeDays)."
    Write-Output "Procedure: $SweepFolder\WEEKLY-SWEEP.md"
    exit 1
}

Write-Output "Dependency sweep: current. The newest record is $($newest.Name), $age days old (limit $MaxAgeDays)."
exit 0
