[CmdletBinding()]
param(
    [switch]$Rendered,
    [string]$ScreenshotDirectory,
    # A game instance of its own (2 or more), so tests can run side by side.
    [int]$Instance = 1
)

$ErrorActionPreference = 'Stop'
if ($ScreenshotDirectory -and !$Rendered) {
    throw 'Screenshots require -Rendered.'
}
$launcher = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'launcher\PvP Test.exe')).Path
$logName = if ($Rendered) { 'game.log' } else { 'game-headless.log' }
$copy = ''
if ($Instance -gt 1) {
    . (Join-Path $PSScriptRoot 'tools\Sweep.ps1')
    Copy-Consent $Instance -Headless:($logName -like '*headless*')
    $logName = $logName -replace '\.log$', "-$Instance.log"
    $copy = "--instance $Instance "
}
$log = Join-Path $PSScriptRoot "launcher\.runtime\$logName"
$settings = @{
    STSPVP_SMOKE = '1'
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_SMOKE_SCREENSHOT = $null
    STSPVP_SMOKE_RESOURCE_SCREENSHOT = $null
    STSPVP_SMOKE_PREVIEW_SCREENSHOT = $null
    STSPVP_SMOKE_RELIC_SCREENSHOT = $null
    STSPVP_SMOKE_KEYWORDS_SCREENSHOT = $null
    STSPVP_SMOKE_ORB_SCREENSHOT = $null
    STSPVP_SMOKE_ORB_LOCAL_SCREENSHOT = $null
    STSPVP_SMOKE_VERSUS_SCREENSHOT = $null
    STSPVP_SMOKE_PICKER_SCREENSHOT = $null
    STSPVP_SMOKE_ARROW_SCREENSHOT = $null
    STSPVP_SMOKE_PAUSE_SCREENSHOT = $null
}
if ($ScreenshotDirectory) {
    $folder = (New-Item -ItemType Directory -Path $ScreenshotDirectory -Force).FullName
    $settings.STSPVP_SMOKE_SCREENSHOT = Join-Path $folder 'native-duel-strike.png'
    $settings.STSPVP_SMOKE_RESOURCE_SCREENSHOT = Join-Path $folder 'native-duel-forge.png'
    $settings.STSPVP_SMOKE_PREVIEW_SCREENSHOT = Join-Path $folder 'native-duel-preview.png'
    $settings.STSPVP_SMOKE_RELIC_SCREENSHOT = Join-Path $folder 'native-duel-relic.png'
    $settings.STSPVP_SMOKE_KEYWORDS_SCREENSHOT = Join-Path $folder 'native-duel-keywords.png'
    $settings.STSPVP_SMOKE_ORB_SCREENSHOT = Join-Path $folder 'native-duel-orbs.png'
    $settings.STSPVP_SMOKE_ORB_LOCAL_SCREENSHOT = Join-Path $folder 'native-duel-orbs-local.png'
    $settings.STSPVP_SMOKE_VERSUS_SCREENSHOT = Join-Path $folder 'pvp-versus-select.png'
    $settings.STSPVP_SMOKE_PICKER_SCREENSHOT = Join-Path $folder 'spawn-cards.png'
    $settings.STSPVP_SMOKE_ARROW_SCREENSHOT = Join-Path $folder 'fool-arrow.png'
    $settings.STSPVP_SMOKE_PAUSE_SCREENSHOT = Join-Path $folder 'duel-pause.png'
}
$saved = @{}
try {
    foreach ($entry in $settings.GetEnumerator()) {
        $saved[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    $started = [DateTime]::UtcNow
    $options = if ($Rendered) { "--offline $copy-- --windowed --resolution 1280x720 --quit-after 6000" }
               else { "--headless $copy-- --quit-after 6000" }
    $game = Start-Process -FilePath $launcher -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($game.ExitCode -ne 0 -or !(Test-Path -LiteralPath $log) -or
        (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $started) {
        throw "The launcher did not finish this test. See launcher/.runtime/launcher.log."
    }
    $markers = Select-String -LiteralPath $log -Pattern '\[PvP Test\] SMOKE (PASS|FAIL)'
    if (!$markers -or $markers.Count -ne 1 -or $markers.Line -notmatch 'SMOKE PASS') {
        if ($markers) { $markers | ForEach-Object { Write-Output $_.Line } }
        throw "The duel smoke did not pass. See $log."
    }
    Write-Output $markers.Line
} finally {
    foreach ($entry in $saved.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
