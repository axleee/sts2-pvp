[CmdletBinding()]
param(
    # Reuse the current build outputs instead of rebuilding and running the unit checks.
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) {
    & (Join-Path $PSScriptRoot 'Build.ps1') -Verify
}

$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Mod\StsPvpTest.json') -Raw | ConvertFrom-Json
$version = $manifest.version
$name = "StsPvp-v$version"
$stage = Join-Path $PSScriptRoot ".work\release\$name"
$output = Join-Path $PSScriptRoot 'release'
$zip = Join-Path $output "$name.zip"

$inputs = @{
    'Install Slay the Spire 2 PvP.exe' = 'launcher\Installer.exe'
    'files\Slay the Spire 2 PvP.exe' = 'launcher\PvP Test.exe'
    'files\mod\StsPvpTest.dll' = 'Mod\bin\Release\net9.0\StsPvpTest.dll'
    'files\mod\StsPvpTest.json' = 'Mod\StsPvpTest.json'
    'README.txt' = 'launcher\RELEASE-README.txt'
    'LICENSE.txt' = 'LICENSE'
}

if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
foreach ($entry in $inputs.GetEnumerator()) {
    $source = Join-Path $PSScriptRoot $entry.Value
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Missing release input $source. Build first."
    }
    $destination = Join-Path $stage $entry.Key
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
}

$readme = Join-Path $stage 'README.txt'
$text = (Get-Content -LiteralPath $readme -Raw).Replace('{GAME}', $manifest.min_game_version).Replace('{MOD}', $version)
Set-Content -LiteralPath $readme -Value $text -Encoding utf8 -NoNewline

New-Item -ItemType Directory -Force -Path $output | Out-Null
if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Value "$hash  $name.zip`n" -NoNewline -Encoding ascii
Write-Output "Release $zip"
Write-Output "SHA256 $hash"
