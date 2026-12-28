# Building and testing

The mod compiles against your installed copy of the game (**v0.115.0**), so you need Slay the Spire 2 on Steam. The release version lives in [StsPvpTest.json](../Mod/StsPvpTest.json).

| Path | Contents |
| --- | --- |
| [Combat](../Combat/README.md) | Duel rules engine and its unit tests, independent of the game |
| `Mod` | The game mod: menus, online play, Blitz, and native card, relic and potion support |
| [launcher](../launcher/README.md) | Launcher and installer |
| `tools/CardCensus` | Offline inventory of the game's cards |
| `docs` | [Combat rules](COMBAT.md), [specification](SPEC.md), [milestones](TODO.md), [card audit](CARD-AUDIT.md), [card census](CARD-CENSUS.md) |

## Rebuild and check

Use a .NET 9 SDK. `Build.ps1` prefers the workspace-local SDK in `.work/dotnet` when present. It compiles against the local Steam game assemblies and builds the WinExe with the Windows .NET Framework C# compiler. For a non-default Steam library, pass `-GameDirectory` with the game's full path.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Verify
```

Run the integration check against the launcher's private profile. The rendered version exercises an actual mouse drag, cancel, and targeted release, and can save screenshots of the health forecast, incoming intent, and Forge. Enable mods in the corresponding disposable profile before running the check.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Duel.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Duel.ps1 -Rendered -ScreenshotDirectory .work
```

## Run a development build

1. Double-click **[PvP Test.exe](../launcher/PvP%20Test.exe)**. For a taskbar shortcut, pin that executable from File Explorer and leave it in the launcher folder.
2. On the first launch, allow mods in the game's prompt. The game closes after saving the choice, and the launcher reopens it with Steam.
3. Select **Multiplayer** at the game main menu, then **PvP** and **Host Duel**. (**Normal** opens the game's own co-op multiplayer.) On the character select, left-click a character for Player 1 and right-click one for Player 2. Every character and Random are available. Player 1's art fills the left side of the versus screen and Player 2's the right. Select **Ready** (the confirm button) once both have picked, then draft.
4. Hover and drag a card from the combat hand. Aim targeted attacks at the rival and release to play. Right-click to cancel. The draw, discard, and exhaust counters open the selected player's piles.
5. Use **Spawn Cards** to search the installed game's card catalog and add a card to the current hand. The list scrolls through every card; Escape closes it. Hover a card for its effect.

**End Turn** locks the active player and fades into the other perspective. Both players get an opening hand before either takes damage. Their opening attacks appear above the rival in round two and land after both players have had a chance to defend. Use **Player 1** and **Player 2** to inspect either perspective during planning. **Escape** or the gear opens the duel's pause menu (the game's own). Its **New Duel** returns to the character select and **Main Menu** leaves the PvP mode; online, **Leave Duel** ends the duel.

The launcher builds a separate game folder in `launcher/.runtime/game` whose files are hardlinks of the Steam installation (no extra disk space), stages the mod there, and uses a private profile. With Steam running it starts the game with Steam (needed for online play); the mod detaches Steam Cloud, so the private profile is never synced. Launching from Steam still runs the unmodded game with the normal profile. See the [launcher details](../launcher/README.md).

## Online play

**PvP** offers **Host Duel**, **Host Blitz** and **Join**. With Steam running, **Host Duel** opens a friends-only two-player lobby tagged as PvP; its invite button opens a small in-game list of online Steam friends. Until a friend joins it is practice: left click picks Player 1, right click Player 2, **Ready** starts a local duel with the **Player 1 / Player 2** and **Spawn Cards** buttons. **Join** lists the Steam friends hosting a PvP lobby (co-op lobbies are left out); a friend with the same mod version can also join from the Steam friends list (Join Game) and lands in the same versus select. Each player picks their own character (the host is Player 1) and readies up; the duel then starts on both PCs.

Online, each PC plays its own side, and End Turn works as in co-op: it darkens, reads **Cancel**, and your character's icon appears above it (your friend sees it too). Click it again to take it back while your friend has not also ended their turn. Once both have, your board stays still (*Resolving…* under the button) while your PC applies your friend's turn out of sight; then the clash plays in your room. You never see the opponent's cards being played, only the clash and what it leaves incoming. The host decides when both are ready, so an undo that crosses the other player's End Turn resolves the same way on both PCs. Both PCs run the duel in lockstep from one seed and compare a state checksum after every clash; a mismatch or a disconnect ends the duel with a message.

Checks: `Test-Lockstep.ps1` replays seeded bot duels in both side orders and requires identical state at every clash. `Test-Online.ps1` runs two game windows on this PC connected over the game's local ENet mode (`-fastmp`), joins through PvP's Join, and plays a bot duel between them in which each side readies and takes it back in the first rounds (`-ScreenshotDirectory` saves the End Turn states and the resolving still).

## Blitz PvP

**Host Blitz** opens the same lobby tagged as a Blitz match (seed `STSPVP-BLITZ-…`); there is no practice and no draft. When both are ready, each PC starts the game's own singleplayer Blitz on the lobby's seed and acts, keeping the lobby's connection open. Rewards, Neow and the merchant only offer cards the duel supports. Heading to an act's boss (or dying in the run) saves the run in memory, returns to the menu and waits for the opponent; both loadouts (deck with upgrades, enchantments, relics, potions, HP and what the run saved on relics and cards, `SavedState`) are exchanged and the duel runs as an online PvP duel with those decks, at the HP the act left, times 1, 2 or 3 by act (exactly 1 HP after a death; max HP still scales) (`BlitzRules`). Afterwards the run reloads at the boss node as a finished fight with the native boss rewards (none after a death) plus a relic for the winner, and the next act follows. The first to two wins takes the match. What the duel changed carries back into the run: max HP (Feed), the potion belt (used potions gone, procured ones kept), relic counters, cards that grow and The Hunt's card rewards. Relic rewards, ancients and potion rewards (like cards) only offer ones that work in a duel.

In every duel (Quick duels too), the native game runs the player's items:
- **Enchantments**: an enchanted card plays natively, so the game's own card play applies the enchantment; Imbued, Perfect Fit, Slither and Slumbering Essence get their duel moments.
- **Relics** listen like the powers cards leave behind (`NativePowerHost`): combat start, turn start and end, card plays, draws and other duel events, the clash's damage, and per-round draw and energy. Relics that change a rule the duel owns (Runic Pyramid, Ice Cream, Lizard Tail, Paper Phrog ...) are resolved by the duel itself (`Combat/DuelRelics.cs`). `NativeRelicAdmission` decides which relics can act: 197 of 316, 116 more have no combat effect, and 3 (Pael's Eye, Fur Coat, Wuppy) show greyed out. Starter relics stay modeled by the duel setup, unless a Blitz run replaced them.
- **Potions** are used from the native potion bar; each use is a recorded input that runs the potion natively in a duel transaction (`NativePotionAdmission` decides which can be used). Potions cannot be discarded in a duel.

Checks: `Test-Online.ps1 -Blitz -DuelHp 14 -Death client` plays a whole match in two windows with bots: each run jumps to the node before the boss, one PC dies in act 1, the duels run at 14 HP. `Test-Loadout.ps1` plays one practice duel per enchantment, relic and potion (`-Kinds enchantment,relic,potion`, `-Items` for a list) and writes `.work\loadout-sweep.tsv`; items with special rules also run the scripted checks in `Mod/ArenaRelicChecks.cs`. Both sweeps split over four game windows (`-Shards`).

## Package a release

`Build-Release.ps1` produces **release/StsPvp-v<version>.zip** with **Install Slay the Spire 2 PvP.exe** at its top level. The installer finds the Steam game, installs the launcher and mod into the game's **StsPvp** folder, and adds Desktop and Start menu shortcuts; it also updates and uninstalls. Player instructions ship in the zip's README.txt ([source](../launcher/RELEASE-README.txt)). It also writes the zip's SHA-256 checksum next to it.

## Combat implementation

Each perspective opens the game's single-player run and combat room. The selected character owns the normal hand, energy counter, piles, header, and starter relic tray. The other character occupies the enemy side as a mirrored, animated player creature. Both views use the same act backdrop. Gold, floor, map progression, and potions are placeholders.

The duel rules own the two private hands, immediate defenses, queued offense, and clash result. A planning hit marks projected loss on the native health bar. At the clash, the room plays the previously announced sequence with native intents, hit reactions, Block feedback, character effects, and game audio. Osty absorbs damage for the Necrobinder as specified by the duel rules.

The dealer's preview carries queued Vulnerable, Poison, and Doom into the following hand. It also shows spent Buffer and retaliation from announced Thorns. Intangible limits each incoming hit to one. Elemental damage uses source colors. Powers leave the playable piles after use, and discarding a Sly card plays it free. Hand Trick grants Sly to one selected skill for the turn, while Master Planner grants it permanently to played skills.

All six starting decks are supported. The developer picker also lists the installed card catalog and labels effects without a duel implementation **Not modeled**. Supported scripts contribute native commands or use an explicit PvP rule when timing differs. The smoke test reports the playable and native-script counts for the installed build. See the [combat implementation notes](../Combat/README.md) and [timing rules](COMBAT.md).
