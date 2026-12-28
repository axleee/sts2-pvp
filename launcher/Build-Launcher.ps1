[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler is unavailable.'
}

# Both exes carry the mod's version, so Windows shows one version for the whole release.
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\Mod\StsPvpTest.json') -Raw | ConvertFrom-Json).version
$work = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot '..\.work')
$versionSource = Join-Path $work.FullName 'LauncherVersion.cs'
Set-Content -LiteralPath $versionSource -Encoding utf8 -Value @(
    "[assembly: System.Reflection.AssemblyVersion(`"$version.0`")]"
    "[assembly: System.Reflection.AssemblyFileVersion(`"$version.0`")]"
    "[assembly: System.Reflection.AssemblyInformationalVersion(`"$version`")]"
)

function Invoke-Csc([string]$Output, [string[]]$Sources, [string[]]$References) {
    $refs = $References | ForEach-Object { "/reference:$_" }
    $manifest = Join-Path $PSScriptRoot 'app.manifest'
    & $compiler /nologo /target:winexe /platform:anycpu /optimize+ "/win32manifest:$manifest" @refs "/out:$Output" @Sources
    if ($LASTEXITCODE -ne 0) {
        throw "Compile of $Output failed with exit code $LASTEXITCODE."
    }
}

$locator = Join-Path $PSScriptRoot 'SteamGameLocator.cs'
Invoke-Csc (Join-Path $PSScriptRoot 'PvP Test.exe') @((Join-Path $PSScriptRoot 'Launcher.cs'), $locator, $versionSource) `
    @('System.Windows.Forms.dll', 'System.Web.Extensions.dll')
Invoke-Csc (Join-Path $PSScriptRoot 'Installer.exe') @((Join-Path $PSScriptRoot 'Installer.cs'), $locator, $versionSource) `
    @('System.Windows.Forms.dll', 'System.Drawing.dll')
