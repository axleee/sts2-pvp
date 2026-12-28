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
    # Games to split the sweep over, side by side.
    [int]$Shards = 4,
    # The card's owner ends round two last (post-clash hooks in the visible room).
    [switch]$OwnerLast
)

# Plays each admitted native-play card once in a fresh duel and writes
# a per-card TSV report. See Mod/ArenaCardSweep.cs for the checks.
$ErrorActionPreference = 'Stop'
if (!$Report) { $Report = Join-Path $PSScriptRoot '.work\card-sweep.tsv' }
$settings = @{
    STSPVP_SWEEP = '1'
    STSPVP_SMOKE = $null
    STSPVP_SMOKE_EXIT = '1'
    STSPVP_SWEEP_CARDS = if ($Cards) { $Cards } else { $null }
    STSPVP_SWEEP_CLASH = if ($NoClash) { '0' } else { $null }
    STSPVP_SWEEP_SEED = "$Seed"
    STSPVP_SWEEP_OWNER_LAST = if ($OwnerLast) { '1' } else { $null }
}
. (Join-Path $PSScriptRoot 'tools\Sweep.ps1')
if (!(Invoke-Sweep -Settings $settings -Report $Report -Marker 'SWEEP' -Shards $Shards -QuitAfter $QuitAfter -Headless:$Headless)) { exit 1 }
