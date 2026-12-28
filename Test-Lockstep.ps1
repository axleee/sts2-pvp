[CmdletBinding()]
param(
    [int]$Duels = 6,
    [int]$Rounds = 6,
    [int]$Seed = 1000,
    [switch]$Headless,
    # Random Blitz loadouts (relics, potions, upgraded and enchanted decks) instead of drafts.
    [switch]$Loadouts,
    # A game instance of its own (2 or more), so tests can run side by side.
    [int]$Instance = 1
)

# Lockstep determinism check: a seeded bot duel is replayed with the opposite side order and
# the engine state must agree at every clash. Failures write both state dumps to .work/lockstep.
$ErrorActionPreference = 'Stop'
$launcher = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'launcher\PvP Test.exe')).Path
$logName = if ($Headless) { 'game-headless.log' } else { 'game.log' }
$copy = ''
if ($Instance -gt 1) {
    . (Join-Path $PSScriptRoot 'tools\Sweep.ps1')
    Copy-Consent $Instance -Headless:($logName -like '*headless*')
    $logName = $logName -replace '\.log$', "-$Instance.log"
    $copy = "--instance $Instance "
}
$log = Join-Path $PSScriptRoot "launcher\.runtime\$logName"
$folder = Join-Path $PSScriptRoot '.work\lockstep'
$settings = @{
    STSPVP_SMOKE = '1'
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_LOCKSTEP = '1'
    STSPVP_LOCKSTEP_DUELS = "$Duels"
    STSPVP_LOCKSTEP_ROUNDS = "$Rounds"
    STSPVP_LOCKSTEP_SEED = "$Seed"
    STSPVP_LOCKSTEP_DIR = $folder
    STSPVP_LOCKSTEP_LOADOUTS = $(if ($Loadouts) { '1' } else { $null })
}
$saved = @{}
try {
    foreach ($entry in $settings.GetEnumerator()) {
        $saved[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    $started = [DateTime]::UtcNow
    $frames = 40000 * [Math]::Max(1, $Duels)
    $options = if ($Headless) { "--headless $copy-- --quit-after $frames" }
               else { "--offline $copy-- --windowed --resolution 1280x720 --quit-after $frames" }
    $game = Start-Process -FilePath $launcher -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($game.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or
        (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw "The launcher did not finish this test. See launcher/.runtime/launcher.log."
    }
    Select-String -LiteralPath $log -Pattern '\] LOCKSTEP ' | ForEach-Object { Write-Output $_.Line }
    $markers = Select-String -LiteralPath $log -Pattern '\[PvP Test\] SMOKE (PASS|FAIL)'
    if (!$markers -or $markers.Count -ne 1 -or $markers.Line -notmatch 'SMOKE PASS') {
        if ($markers) { $markers | ForEach-Object { Write-Output $_.Line } }
        throw "The lockstep check did not pass. See $log and $folder."
    }
    Write-Output $markers.Line
} finally {
    foreach ($entry in $saved.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
