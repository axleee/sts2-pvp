[CmdletBinding()]
param(
    [string]$Dotnet,
    [string]$GameDirectory = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Slay the Spire 2",
    [switch]$Verify
)

$ErrorActionPreference = 'Stop'
$work = Join-Path $PSScriptRoot '.work'
if (-not $Dotnet) {
    $portable = Join-Path $work 'dotnet\dotnet.exe'
    $Dotnet = if (Test-Path -LiteralPath $portable) { $portable } else { 'dotnet' }
}

$existing = @{}
$isolated = @{
    DOTNET_CLI_HOME = (Join-Path $work 'dotnet-home')
    NUGET_PACKAGES = (Join-Path $work 'nuget')
    APPDATA = (Join-Path $work 'build-appdata')
    LOCALAPPDATA = (Join-Path $work 'build-localappdata')
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
}
$mod = Join-Path $PSScriptRoot 'Mod\StsPvpTest.csproj'
$tests = Join-Path $PSScriptRoot 'Combat\tests\Combat.Tests.csproj'
$restoreConfig = Join-Path $work 'NuGet.Config'

function Invoke-Dotnet {
    & $Dotnet @args
    if ($LASTEXITCODE -ne 0) {
        throw ".NET command failed with exit code $LASTEXITCODE."
    }
}

try {
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    foreach ($entry in $isolated.GetEnumerator()) {
        $existing[$entry.Key] = [Environment]::GetEnvironmentVariable($entry.Key, 'Process')
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
    Set-Content -LiteralPath $restoreConfig -Value '<configuration><packageSources><clear /></packageSources></configuration>' -Encoding utf8
    Invoke-Dotnet restore $mod --configfile $restoreConfig "-p:Sts2GameDir=$GameDirectory" --nologo
    Invoke-Dotnet build $mod -c Release --no-restore "-p:Sts2GameDir=$GameDirectory" --nologo
    if ($Verify) {
        Invoke-Dotnet restore $tests --configfile $restoreConfig --nologo
        Invoke-Dotnet run --project $tests -c Release --no-restore
    }
    & (Join-Path $PSScriptRoot 'launcher\Build-Launcher.ps1')
} finally {
    foreach ($entry in $existing.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}
