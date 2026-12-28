[CmdletBinding()]
param(
    [int]$Rounds = 4,
    [int]$Seed = 77,
    [string]$ScreenshotDirectory,
    # Blitz PvP instead of Quick PvP: Host Blitz / Join, both native Blitz runs on one seed.
    [switch]$Blitz,
    # Blitz: every duel at this HP (both PCs), so the bots finish quickly; 0 = the runs' HP.
    [int]$DuelHp = 0,
    # Blitz: 'host' or 'client' dies in act 1's first fight (the duel follows at half HP).
    [string]$Death
)

# Local online check: two game windows on this PC, connected over ENet (127.0.0.1:33771, the
# game's -fastmp mode). Instance 1 hosts Quick PvP, instance 2 joins through Quick PvP's Join
# screen; both pick, ready up and let a bot play their own side. Each PC readies and undoes End
# Turn in the first rounds. Every clash checksum must agree. -ScreenshotDirectory saves captures
# of the ready states and the still shown while the opponent's turn resolves.
$ErrorActionPreference = 'Stop'
$launcher = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'launcher\PvP Test.exe')).Path
$runtime = Join-Path $PSScriptRoot 'launcher\.runtime'

# The second profile needs the same mod consent as the first (the consent prompt needs a click).
$consent = Join-Path $runtime 'userdata\SlayTheSpire2\default\1\settings.save'
if (!(Test-Path -LiteralPath $consent)) { throw "Run the launcher once and allow mods first ($consent is missing)." }
# Offline, the game names the client's account folder after its ENet client id (1001).
foreach ($account in '1', '1001') {
    $second = Join-Path $runtime "userdata-2\SlayTheSpire2\default\$account"
    New-Item -ItemType Directory -Force -Path $second | Out-Null
    Copy-Item -LiteralPath $consent -Destination (Join-Path $second 'settings.save') -Force
}

$frames = 30000 + 8000 * $Rounds
$common = @{ STSPVP_SMOKE = '1'; STSPVP_SMOKE_EXIT = '1'; STSPVP_ONLINE_ROUNDS = "$Rounds"; STSPVP_ONLINE_SEED = "$Seed"
    STSPVP_ONLINE_MODE = $(if ($Blitz) { 'blitz' } else { $null })
    STSPVP_BLITZ_DUEL_HP = $(if ($DuelHp -gt 0) { "$DuelHp" } else { $null })
    STSPVP_BLITZ_DEATH = $(if ($Death) { $Death } else { $null })
    STSPVP_ONLINE_SHOTS = $(if ($ScreenshotDirectory) { (New-Item -ItemType Directory -Force -Path $ScreenshotDirectory).FullName } else { $null }) }
$saved = @{}
foreach ($name in @($common.Keys) + 'STSPVP_ONLINE') { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
function Start-Instance([string]$Role, [string]$Arguments) {
    foreach ($entry in $common.GetEnumerator()) { [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process') }
    [Environment]::SetEnvironmentVariable('STSPVP_ONLINE', $Role, 'Process')
    for ($attempt = 0; $attempt -lt 18; $attempt++) {
        try { return Start-Process -FilePath $launcher -ArgumentList $Arguments -WindowStyle Hidden -PassThru -ErrorAction Stop }
        catch { if ($_.Exception.Message -notmatch 'Access is denied') { throw }; Start-Sleep -Seconds 5 }
    }
    throw "The launcher could not be started (antivirus scan?)."
}
try {
    $started = [DateTime]::UtcNow
    $hostGame = Start-Instance 'host' "--offline -- --fastmp --windowed --resolution 960x540 --position 0,60 --quit-after $frames"
    Start-Sleep -Seconds 12
    $clientGame = Start-Instance 'client' "--offline --instance 2 -- --fastmp --clientId=1001 --windowed --resolution 960x540 --position 970,60 --quit-after $frames"
    $hostGame.WaitForExit()
    $clientGame.WaitForExit()
    $failed = $false
    foreach ($log in 'game.log', 'game-2.log') {
        $path = Join-Path $runtime $log
        if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).LastWriteTimeUtc -lt $started) {
            Write-Output "$log was not written by this run."
            $failed = $true
            continue
        }
        Select-String -LiteralPath $path -Pattern '\] ONLINE ' | ForEach-Object { Write-Output "$log $($_.Line)" }
        $markers = Select-String -LiteralPath $path -Pattern '\[PvP Test\] SMOKE (PASS|FAIL)'
        if (!$markers -or $markers.Count -ne 1 -or $markers.Line -notmatch 'SMOKE PASS') {
            if ($markers) { $markers | ForEach-Object { Write-Output "$log $($_.Line)" } }
            $failed = $true
        } else {
            Write-Output "$log $($markers.Line)"
        }
    }
    if ($failed) { throw 'The online check did not pass. See launcher/.runtime/game.log and game-2.log.' }
} finally {
    foreach ($entry in $saved.GetEnumerator()) { [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process') }
}
