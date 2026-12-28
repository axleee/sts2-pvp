# Specification

## Entry points

- A pinnable Windows launcher starts the installed Steam beta from a separate folder of hardlinks with the PvP mod staged beside it, so Steam's own launch never loads the mod. It uses a private profile and starts with Steam when Steam is running; the mod detaches Steam Cloud.
- In the launched game, **Multiplayer** offers **Normal** (native co-op) and **PvP**. PvP uses a copy of the native character select with every character and Random available: left click picks Player 1, right click Player 2 (local testing until networking exists), shown as a slanted versus background. **Ready** starts a duel with their regular starting decks.

## Online PvP (in progress)

- Decisions (2026-11-28): install into `<Steam game>\StsPvp\`; private profile and no Steam Cloud; both players open the PvP launcher before inviting; practice with both sides local stays inside PvP (right click picks Player 2 while nobody has joined).
- Networking reuses the native Steam lobby, handshake (version and mod list must match) and join flow. The duel runs in lockstep: both PCs simulate both sides from one seed, only inputs travel, a state checksum is compared every round, and a disconnect closes the duel.
- A release is a zip with an installer at its top level that finds the Steam game and installs the launcher and mod into its `StsPvp` folder.
- Lobby: PvP > Host hosts (Steam; ENet with `-fastmp` for local tests) with a `STSPVP-` seed and Steam lobby data `stspvp=pvp`; a joining PC with the mod opens the PvP select. PvP > Join lists only friends whose lobby carries that tag (lobbies stay friends-only). Host = Player 1. Right click (Player 2) and the Player 1 / Player 2 and Spawn Cards buttons exist only in practice. The lobby's invite button opens the game's popup frame with online Steam friends (no overlay needed).
- Online End Turn is a ready toggle as in co-op (decided 2026-11-29): darkened button with the native undo label, native vote icons above it for each ready player on both PCs, undo until the other is also ready. The host decides the commit (`Combat/DuelReady.cs`), so both PCs agree when an undo crosses the other's ready.
- Online turn order on each PC after the commit: the local end of turn first, then the opponent's turn replayed out of sight under a still of the local board (no dark cover, no opponent cards), whose End Turn resolves the clash; the clash is shown in the local room.
- Acceptance: `Test-Lockstep.ps1` (both side orders agree at every clash) and `Test-Online.ps1` (two windows over ENet, every clash checksum agrees) pass; a Steam test between two accounts plays a duel to the end.

## Blitz PvP (in progress)

Decisions (2026-11-29).

- Two players with the mod play the native Blitz on one seed, each in their own native singleplayer run (3 acts; each act is the fixed path Ancient, Monster, Monster, Shop, Elite, Treasure, Rest, Boss). They build decks independently.
- Every act's boss is replaced by a duel against the other player with the rules and presentation of PvP. Both enter with the HP the act left them and everything they built: deck with upgrades, enchantments and growth, relics with their counters, and potions. Current and max HP are doubled in act 2 and tripled in act 3, so a run at 60/80 fights its act 3 duel at 180/240 (decided 2026-12-28).
- Best of three: the first player to win two duels wins the match, so a match ends after act 2 at 2-0; a 1-1 decides in act 3.
- After a duel both players receive Blitz's normal boss rewards for that act; the winner also gets a bonus relic chest. Then the next act starts normally.
- Card rewards, Neow's picks, transforms and the merchant offer only cards the duel supports; relic and potion rewards only ones that act in a duel (or relics without a combat effect).
- Enchantments, relics and potions act in every duel (Quick duels too) through the native game: enchanted cards play natively, admitted relics hear the duel's hooks, potions are used from the native bar as recorded inputs. The exceptions are Pael's Eye and Ambergris (extra turns), Fur Coat (banned in the native Blitz) and Wuppy (event only); a relic the duel cannot run shows greyed out.
- After a duel the run keeps what the duel changed: max HP (Feed and similar, not scaled by act), the potion belt, relic counters and used-up relics, cards that grow (Genetic Algorithm), The Hunt's card rewards (decided 2026-11-30). Gold needs nothing (Blitz has no use for it).
- A player who dies in their run skips the rest of that act and enters its duel at exactly 1 HP in every act (max HP still scales). Their next act starts normally, without the rewards they missed.
- Lobby: PvP > Host Blitz hosts a PvP lobby whose seed is tagged `STSPVP-BLITZ-`; Join works for both modes. Both pick characters and ready up; both runs start on the lobby seed.
- Flow at a boss: the run is saved and left for the menu, the player waits for the opponent, both exchange their loadouts, the duel runs in the arena, then the run is reloaded at the boss node and continues with the rewards.
- Acceptance: two windows over ENet play a Blitz PvP match to its result with bots driving both runs and duels; each duel's checksums agree; the decks in each duel match the runs that built them.

## Duel test

- One person controls both sides. Switch perspectives at any time and play only from the selected side's hand. A locked side remains inspectable.
- Display public HP, defenses and intent, along with the selected side's hand, energy and planning preview. Both sides must press **End Turn** before advancing.
- Follow [COMBAT.md](COMBAT.md) for immediate defense, announced offense, the empty opening, clash timing and double knockout.
- The developer card picker enumerates the running build's card models and can insert any card into the selected hand. Cards with effects outside the scaffold remain visibly marked and cannot silently resolve using incomplete rules.

## Acceptance

1. The launcher builds into a directly runnable Windows application and starts the matching beta from its isolated runtime.
2. The normal game entry point does not receive the PvP mod or its save data.
3. The main menu opens the character picker, and all selectable characters load their starter decks.
4. In one local duel, queue an attack, lock either side, switch perspective, and lock the other side. The first trade occurs after another round of input from both sides.
5. From the developer picker add a card to either hand and play a supported card. Verify damage prediction and immediate defense in the combat UI.

## Arena presentation

- Pick a native act or boss backdrop once per duel. Both perspectives use the same stage, which has no effect on combat or draw RNG.
- Mount a native run and combat room for the selected perspective. The local player is on the left. A mirrored player character occupies the enemy side and accepts native targeting. Replace the room under a black fade at handoff, preserving both players' hands, the backdrop and their queues.
- During planning, animate the selected player's attack into a projected target. Keep projected HP distinct from actual HP. A thought-bubble treatment can come after the damage preview is readable.
- When both lock, present the previously committed rival actions in enemy-turn order, followed by the local sequence and aftermath. Calculate both sides' hits before checking defeat. Presentation order has no effect on damage or ties.
- Place the red intent above the rival. Preserve hit order and use a shorthand such as **3 × 6** for consecutive equal hits. Keep pending debuff identities hidden.

## Native card integration checkpoint

## Complete duel card coverage

Implement every currently unmodeled card from the installed catalog that is allowed by the PvP rules. Preserve the explicit Expose and Stun exclusions throughout play and generation. Resolve additional exclusion questions against the existing card audit before changing the pool.

Use native card scripts, model state, choice screens, and shared lifecycle hooks wherever possible. Support persistent powers, generated and upgraded card instances, conditional costs, resource changes, autoplay, and draw/discard/exhaust triggers. Apply immediate defenses once and announce offensive output before its resolving clash.

Acceptance requires an exported per-card inventory accounting for every installed ID, execution checks for each admitted card, timing regressions for shared mechanisms, and native interaction checks for choices and perspective changes. A card's inclusion must cover its complete effect and riders.

The native hand, target manager, End Turn button, pile inspectors, relic tray, character attachments and creature displays operate in a duel-scoped combat context. The native play dispatch hands a validated card and target to the duel. The rule engine advances once per accepted play or lock. The room projects its result back onto the visible player and opponent. Keep map and progression actions unavailable in this test.

Admit native scripts whose supported commands can be captured against disposable models, with verified command boundaries for v0.113.1, v0.114.0 and v0.115.0. Give state-dependent effects explicit rules, including Body Slam's use of Block at play time. Additional powers, relic hooks and card triggers need timing tests before they can join the playable catalog.
