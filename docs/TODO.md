# Milestones

- [x] Identify the installed beta and obtain its build references.
- [x] Build the isolated Windows launcher and game mod.
- [x] Wire the main menu, character selection, perspective switch and developer card picker.
- [x] Verify the duel rules with deterministic combat checks and smoke-test the native game.
- [x] Build the two perspective presentations with a shared native backdrop, native card faces and a fade on handoff.
- [x] Animate both committed attack sequences from the shared clash log.
- [x] Exercise native Charge, Forge, and Strike commands through the duel adapter.
- [x] Reuse native health, energy, targeting, card selection, attachments, and combat sounds.
- [x] Admit compatible card scripts through shared command capture.
- [x] Host the native run and combat room with two targetable character actors, the local player's starter relics, and a placeholder progression header.
- [x] Use native hand input, targeting, pile inspectors, End Turn, intents, health bars and character attachments across handoffs.
- [x] Play supported card animations, hit effects, and Block feedback from the ordered clash result.
- [x] Correct forecast debuffs, per-hit Intangible, Buffer consumption, retaliation presentation and damage source colors.
- [x] Restore relic/card inspection, pile keyword tips, power removal, printed and granted Sly, and safe exhaust transitions.
- [x] Verify Osty health, orb counters and cues, bow melodies and arrows, blade hover and hidden Forge through native and rendered v0.114.0 probes.
- [ ] Extend card and relic coverage as additional stateful effects receive tested PvP timing rules.

## Complete card coverage

- [ ] Export the installed catalog and reconcile every unmodeled card with explicit exclusions.
- [ ] Extend shared native execution for stateful effects, choices, persistent powers and card instances.
- [ ] Implement remaining effect families and apply their established PvP timing rules.
- [ ] Exercise every admitted card and verify generation respects exclusions.
- [ ] Run combat regressions and native headless/rendered interaction checks.

## Online Quick PvP

- [x] M1. Launcher v2: hardlinked runtime folder, installed and dev layouts, Steam online with consent carried over, no Steam Cloud.
- [x] M2. Installer exe, release zip and build script; uninstall.
- [x] M3. Input log, duel state checksum and an offline replay determinism test (Test-Lockstep.ps1).
- [x] M4. Lobby: host and join through the native net service (two local instances over ENet first), PvP routing, networked versus select (coded).
- [x] M5. Lockstep duel: send inputs, replay the remote side, compare checksums, close on disconnect (coded; Test-Online.ps1).
- [x] M6. Steam invites (in-game friend list) and joining from the friends list; test with two Steam accounts (two players).
- [x] M7. First-duel feedback: compact native invite popup, native pause menu, Quick PvP Host / Join (friends' PvP lobbies), co-op style End Turn ready / undo with icons, still own board while resolving.
- [ ] M7 on Steam: two players check Join's lobby list, the invite popup and the ready / undo flow.

## Blitz PvP

- [x] A. Fixes from the v0.4.1 online test (blade visuals, projected HP overlay); lobby player list at 16:9 awaits a Steam screenshot.
- [x] B1. Host Blitz / Join, parallel native singleplayer Blitz runs on one seed, connection kept open.
- [x] B2. Card pools limited to duel-supported cards.
- [x] B3. Boss or death to duel and back: save and leave the run, wait, loadout exchange, duel, reload with rewards; score and match end.
- [x] B4. Upgraded cards in the duel.
- [x] B5. Enchantments in the duel (all 22 pass the loadout sweep).
- [ ] B6. Relics in the duel (165 of 316 act; 38 need more duel hooks: pile changes, own HP changes, Runic Pyramid, Ice Cream, Lizard Tail, Infused Core's Lightning bonus ...).
- [ ] B7. Potions in the duel (native bar, recorded input); relic/potion rewards limited to duel-usable ones; max HP and potions carried back.
- [ ] B8. End-to-end bot match over ENet with real runs and a release.
