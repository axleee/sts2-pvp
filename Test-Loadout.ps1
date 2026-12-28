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
    [switch]$Headless,
    # Games to split the sweep over, side by side.
    [int]$Shards = 4
)

# One practice duel per enchantment / relic / potion, built from a Blitz-style loadout, with
# per-item checks and a TSV report. See Mod/ArenaLoadoutSweep.cs for the checks.
$ErrorActionPreference = 'Stop'
if (!$Report) { $Report = Join-Path $PSScriptRoot '.work\loadout-sweep.tsv' }
$settings = @{
    STSPVP_SWEEP = 'loadout'
    STSPVP_SMOKE = $null
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_SWEEP_ITEMS = if ($Items) { $Items } else { $null }
    STSPVP_SWEEP_KINDS = if ($Kinds) { $Kinds } else { $null }
    STSPVP_SWEEP_SEED = "$Seed"
}
. (Join-Path $PSScriptRoot 'tools\Sweep.ps1')
if (!(Invoke-Sweep -Settings $settings -Report $Report -Marker 'LOADOUT SWEEP' -Shards $Shards -QuitAfter $QuitAfter -Headless:$Headless)) { exit 1 }
