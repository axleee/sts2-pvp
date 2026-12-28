[CmdletBinding()]
param(
    # Comma-separated card IDs to sweep; default is every admitted native-play card.
    [string]$Cards,
    # Skip the clash rounds after each play (faster; checks planning only).
    [switch]$NoClash,
    # Defaults to .work\card-sweep.tsv in the repository.
    [string]$Report,
    # Duel seed for every fresh duel, so runs are reproducible.
    [int]$Seed = 1,
    # Godot main-loop iterations before the game force-quits.
    [int]$QuitAfter = 600000,
    # Run without a window (faster). The default shows the game as it plays.
    [switch]$Headless,
    # The card's owner ends round two last (post-clash hooks in the visible room).
    [switch]$OwnerLast
)

# Plays each admitted native-play card once in a fresh duel and writes
# a per-card TSV report. See Mod/ArenaCardSweep.cs for the checks.
$ErrorActionPreference = 'Stop'
if (!$Report) { $Report = Join-Path $PSScriptRoot '.work\card-sweep.tsv' }
$launcher = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'launcher\PvP Test.exe')).Path
$logName = if ($Headless) { 'game-headless.log' } else { 'game.log' }
$log = Join-Path $PSScriptRoot "launcher\.runtime\$logName"
New-Item -ItemType Directory -Path (Split-Path -Parent $Report) -Force | Out-Null
$Report = [IO.Path]::GetFullPath($Report)
if (Test-Path -LiteralPath $Report) { Remove-Item -LiteralPath $Report -Force }
$settings = @{
    STSPVP_SWEEP = '1'
    STSPVP_SMOKE = $null
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_SWEEP_REPORT = $Report
    STSPVP_SWEEP_CARDS = if ($Cards) { $Cards } else { $null }
    STSPVP_SWEEP_CLASH = if ($NoClash) { '0' } else { $null }
    STSPVP_SWEEP_SEED = "$Seed"
    STSPVP_SWEEP_OWNER_LAST = if ($OwnerLast) { '1' } else { $null }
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
    $game = Start-Process -FilePath $launcher -ArgumentList $options `
        -WindowStyle Hidden -Wait -PassThru
    if ($game.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or
        (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw "The launcher did not finish the sweep. See launcher/.runtime/launcher.log."
    }
    $done = Select-String -LiteralPath $log -Pattern '\[PvP Test\] SWEEP (DONE|ABORT)'
    if (!$done -or $done.Line -notmatch 'SWEEP DONE') {
        if ($done) { $done | ForEach-Object { Write-Output $_.Line } }
        throw "The card sweep did not finish. See $log."
    }
    Write-Output $done.Line
    Write-Output "Report: $Report"
    $failed = Select-String -LiteralPath $log -Pattern '\[PvP Test\] SWEEP FAIL '
    if ($failed) { exit 1 }
} finally {
    foreach ($entry in $saved.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
