# Every profile needs the first one's mod consent (the consent prompt needs a click).
function Copy-Consent([int]$Instance, [switch]$Headless) {
    $suffix = if ($Headless) { '-headless' } else { '' }
    $runtime = Join-Path (Split-Path -Parent $PSScriptRoot) 'launcher\.runtime'
    $consent = Join-Path $runtime "userdata$suffix\SlayTheSpire2\default\1\settings.save"
    if (!(Test-Path -LiteralPath $consent)) { throw "Run a test once in the first game instance ($consent is missing)." }
    $target = Join-Path $runtime "userdata$suffix-$Instance\SlayTheSpire2\default\1"
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item -LiteralPath $consent -Destination (Join-Path $target 'settings.save') -Force
}

# Shared by Test-Loadout.ps1 and Test-CardSweep.ps1: runs one sweep split over several game
# windows on this PC (the launcher's --instance: own profile, cache and log) and merges the reports.
function Invoke-Sweep {
    param([hashtable]$Settings, [string]$Report, [string]$Marker, [int]$Shards, [int]$QuitAfter, [switch]$Headless)
    $root = Split-Path -Parent $PSScriptRoot
    $launcher = (Resolve-Path -LiteralPath (Join-Path $root 'launcher\PvP Test.exe')).Path
    $runtime = Join-Path $root 'launcher\.runtime'
    New-Item -ItemType Directory -Path (Split-Path -Parent $Report) -Force | Out-Null
    $Report = [IO.Path]::GetFullPath($Report)
    if (Test-Path -LiteralPath $Report) { Remove-Item -LiteralPath $Report -Force }
    $suffix = if ($Headless) { '-headless' } else { '' }

    for ($i = 2; $i -le $Shards; $i++) { Copy-Consent $i -Headless:$Headless }

    $names = @($Settings.Keys) + 'STSPVP_SWEEP_REPORT', 'STSPVP_SWEEP_SHARD'
    $saved = @{}
    foreach ($name in $names) { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
    $started = [DateTime]::UtcNow
    $games = @()
    try {
        foreach ($entry in $Settings.GetEnumerator()) { [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process') }
        for ($i = 0; $i -lt $Shards; $i++) {
            $part = if ($Shards -gt 1) { "$Report.$i" } else { $Report }
            if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part -Force }
            [Environment]::SetEnvironmentVariable('STSPVP_SWEEP_REPORT', $part, 'Process')
            [Environment]::SetEnvironmentVariable('STSPVP_SWEEP_SHARD', "$i/$Shards", 'Process')
            $instance = if ($i -gt 0) { "--instance $($i + 1) " } else { '' }
            $window = if ($Shards -gt 1) { "--resolution 960x540 --position $(($i % 2) * 970),$([math]::Floor($i / 2) * 570 + 30)" } else { '--resolution 1280x720' }
            $options = if ($Headless) { "--headless $instance-- --quit-after $QuitAfter" }
                       else { "--offline $instance-- --windowed $window --quit-after $QuitAfter" }
            $log = Join-Path $runtime "game$suffix$(if ($i -gt 0) { "-$($i + 1)" }).log"
            $games += [pscustomobject]@{ Process = Start-Process -FilePath $launcher -ArgumentList $options -WindowStyle Hidden -PassThru; Log = $log; Report = $part }
            # The first copy may still be staging the game's files.
            if ($i -eq 0 -and $Shards -gt 1) { Start-Sleep -Seconds 6 }
        }
        foreach ($game in $games) {
            $finished = $null
            while (!$game.Process.WaitForExit(1000)) {
                # A finished game that freezes while closing (seen once): its report is written, so end it.
                if (!$finished -and (Test-Path -LiteralPath $game.Log) -and (Get-Item -LiteralPath $game.Log).LastWriteTimeUtc -gt $started -and
                    (Select-String -LiteralPath $game.Log -Pattern "\[PvP Test\] $Marker (DONE|ABORT)" -Quiet)) { $finished = [DateTime]::UtcNow }
                if ($finished -and ([DateTime]::UtcNow - $finished).TotalSeconds -gt 30) {
                    Write-Host "A game froze while closing and was ended ($($game.Log))."
                    Get-CimInstance Win32_Process -Filter "ParentProcessId=$($game.Process.Id) AND Name='SlayTheSpire2.exe'" |
                        ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
                    $game.Process.WaitForExit(10000) | Out-Null
                    break
                }
            }
        }
    } finally {
        foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') }
    }

    $failed = $false
    $totals = @{ pass = 0; warn = 0; fail = 0; skip = 0 }
    $rows = @()
    foreach ($game in $games) {
        if (!(Test-Path -LiteralPath $game.Log) -or (Get-Item -LiteralPath $game.Log).LastWriteTimeUtc -lt $started) {
            throw "The launcher did not finish the sweep. See launcher/.runtime/launcher*.log."
        }
        $done = Select-String -LiteralPath $game.Log -Pattern "\[PvP Test\] $Marker (DONE|ABORT)"
        if (!$done -or $done.Line -notmatch "$Marker DONE: (\d+) pass, (\d+) warn, (\d+) fail, (\d+) skip") {
            if ($done) { $done | ForEach-Object { Write-Host $_.Line } }
            throw "The sweep did not finish. See $($game.Log)."
        }
        $totals.pass += [int]$Matches[1]; $totals.warn += [int]$Matches[2]
        $totals.fail += [int]$Matches[3]; $totals.skip += [int]$Matches[4]
        Select-String -LiteralPath $game.Log -Pattern "\[PvP Test\] $Marker (FAIL|WARN|SKIP) " | ForEach-Object { Write-Host $_.Line }
        if ($Shards -gt 1) {
            $lines = @(Get-Content -LiteralPath $game.Report -Encoding UTF8)
            if (!$rows) { $rows = @($lines[0]) }
            $rows += @($lines | Select-Object -Skip 1)
            Remove-Item -LiteralPath $game.Report -Force
        }
    }
    if ($Shards -gt 1) { [IO.File]::WriteAllLines($Report, [string[]]$rows) }
    $seconds = [int]([DateTime]::UtcNow - $started).TotalSeconds
    Write-Host "$Marker TOTAL: $($totals.pass) pass, $($totals.warn) warn, $($totals.fail) fail, $($totals.skip) skip ($Shards game(s), $seconds s)"
    Write-Host "Report: $Report"
    return $totals.fail -eq 0
}
