[CmdletBinding()]
param(
    # Comma-separated ids to sweep (enchantment, relic or potion ids); default is every one.
    [string]$Items,
    # Comma-separated kinds: enchantment, relic, potion. Default: all wired kinds.
    [string]$Kinds,
    # Defaults to .work\loadout-sweep.tsv in the repository.
    [string]$Report,
    # Duel seed for every fresh duel, so runs are reproducible.
    [int]$Seed = 1,
    # Godot main-loop iterations before the game force-quits.
    [int]$QuitAfter = 600000,
    # Run without a window (faster). The default shows the game as it plays.
    [switch]$Headless
)

# One practice duel per enchantment / relic / potion, built from a Blitz-style loadout, with
# per-item checks and a TSV report. See Mod/ArenaLoadoutSweep.cs for the checks.
$ErrorActionPreference = 'Stop'
if (!$Report) { $Report = Join-Path $PSScriptRoot '.work\loadout-sweep.tsv' }
$launcher = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'launcher\PvP Test.exe')).Path
$logName = if ($Headless) { 'game-headless.log' } else { 'game.log' }
$log = Join-Path $PSScriptRoot "launcher\.runtime\$logName"
New-Item -ItemType Directory -Path (Split-Path -Parent $Report) -Force | Out-Null
$Report = [IO.Path]::GetFullPath($Report)
if (Test-Path -LiteralPath $Report) { Remove-Item -LiteralPath $Report -Force }
$settings = @{
    STSPVP_SWEEP = 'loadout'
    STSPVP_SMOKE = $null
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_SWEEP_REPORT = $Report
    STSPVP_SWEEP_ITEMS = if ($Items) { $Items } else { $null }
    STSPVP_SWEEP_KINDS = if ($Kinds) { $Kinds } else { $null }
    STSPVP_SWEEP_SEED = "$Seed"
}
$saved = @{}
try {
    foreach ($entry in $settings.GetEnumerator()) {
        $saved[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    $started = [DateTime]::UtcNow
    $options = if ($Headless) { "--headless -- --quit-after $QuitAfter" }
               else { "--offline -- --windowed --resolution 1280x720 --quit-after $QuitAfter" }
    $game = Start-Process -FilePath $launcher -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($game.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or
        (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw "The launcher did not finish the sweep. See launcher/.runtime/launcher.log."
    }
    $done = Select-String -LiteralPath $log -Pattern '\[PvP Test\] LOADOUT SWEEP (DONE|ABORT)'
    if (!$done -or $done.Line -notmatch 'SWEEP DONE') {
        if ($done) { $done | ForEach-Object { Write-Output $_.Line } }
        throw "The loadout sweep did not finish. See $log."
    }
    Select-String -LiteralPath $log -Pattern '\[PvP Test\] LOADOUT SWEEP (FAIL|WARN|SKIP) ' | ForEach-Object { Write-Output $_.Line }
    Write-Output $done.Line
    Write-Output "Report: $Report"
    $failed = Select-String -LiteralPath $log -Pattern '\[PvP Test\] LOADOUT SWEEP FAIL '
    if ($failed) { exit 1 }
} finally {
    foreach ($entry in $saved.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
