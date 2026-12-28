# Event, quest, curse, status, and generated card audit

These main v0.111.1 entries include cards that may never appear in a standard duel deck. Ratings describe how their effects fit if available. See [audit scope and sources](CARD-AUDIT.md) and [case lookup](CARD-AUDIT-CASES.md).

## Event and Ancient (28)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Abundance | ABUNDANCE | Timing | K | Offer legal upgraded Powers privately with deterministic selection and turn-local cost. |
| Apotheosis | APOTHEOSIS | Timing | B | Upgrade cards now and preserve numeric payloads already committed. |
| Apparition | APPARITION | Clean | — | Intangible applies to this clash using the agreed per-event rule. |
| Brightest Flame | BRIGHTEST_FLAME | Timing | F, L | Energy and draw are immediate. Resolve Max HP loss locally and decide whether it persists between bouts. |
| Byrd Swoop | BYRD_SWOOP | Clean | — | Queue the single hit. |
| Caltrops | CALTROPS | Timing | C | Announce persistent backlash before attacks become eligible. |
| Clash | CLASH | Clean | — | Check the current hand for the play gate and queue the hit. |
| Distraction | DISTRACTION | Timing | K | Draw the random Skill from a duel-legal pool. |
| Dual Wield | DUAL_WIELD | Clean | — | Copy the chosen card in the owner's hand now. |
| Enlightenment | ENLIGHTENMENT | Clean | — | Change cost on eligible cards in the current hand. |
| Entrench | ENTRENCH | Clean | — | Double current Block immediately. |
| Exterminate | EXTERMINATE | Clean | — | Queue each area hit using standard opposing targets. |
| Feeding Frenzy | FEEDING_FRENZY | Timing | B | Capture the temporary Strength on attacks committed this turn. |
| Hello World | HELLO_WORLD | Timing | K | Generate a legal Common from the owner's seeded stream at draw phase timing. |
| Mad Science | MAD_SCIENCE | Design | A, F, K, L | Audit all nine riders. Sapping splits Weak and Vulnerable, Violence queues separate hits, and Choking queues HP loss per play. Block, energy, draw, Strength, Dexterity and discounts work locally. Chaos uses the legal generator pool and Improvement needs a post-bout persistence rule. |
| Maul | MAUL | Timing | B | Capture both hit values before the self-scaling increase and update future copies. |
| Metamorphosis | METAMORPHOSIS | Timing | K | Generate legal Attacks and preserve their combat-long discounts. |
| Neow's Fury | NEOWS_FURY | Clean | — | Queue the hit and select discard cards now. |
| Outmaneuver | OUTMANEUVER | Clean | — | Credit energy at next planning start. |
| Peck | PECK | Clean | — | Queue the individual hits including the upgraded extra hit. |
| Rebound | REBOUND | Timing | F | Queue the hit and attach the next-play rule immediately. Do not wait for the hit to move the later card. |
| Relax | RELAX | Clean | — | Gain current Block and schedule the next planning benefits. |
| Rip and Tear | RIP_AND_TEAR | Timing | I, K | Resolve one legal target per hit with seeded selection when there are multiple bodies. |
| Squash | SQUASH | Timing | A | Use the same split Vulnerable application as Bash. |
| Stack | STACK | Clean | — | Count the current discard pile and grant Block now. |
| Toric Toughness | TORIC_TOUGHNESS | Clean | — | Grant current Block and schedule the start-of-planning installments after Block reset. |
| Whistle | WHISTLE | PvE | J | Stun would require a rule for removing committed counterattacks. |
| Wish | WISH | Clean | — | Select from the owner's draw pile now. |

## Quest (4)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Byrdonis Egg | BYRDONIS_EGG | PvE | L | Hatching belongs to the run's rest-site flow. |
| Dowsing | DOWSING | PvE | L | Room visits and transformation belong to the run flow. |
| Lantern Key | LANTERN_KEY | PvE | L | The event unlock belongs to the run map. |
| Spoils Map | SPOILS_MAP | PvE | L | The marked reward site belongs to the run map. |

## Curse (18)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Ascender's Bane | ASCENDERS_BANE | Clean | — | Keep as a dead draw with its native removal keywords. |
| Bad Luck | BAD_LUCK | Timing | F | Record owner-side HP loss if held at planning lock. |
| Clumsy | CLUMSY | Clean | — | Keep the native dead-draw and Ethereal behavior. |
| Curse of the Bell | CURSE_OF_THE_BELL | Clean | — | Keep as a dead draw with its native removal restriction. |
| Debt | DEBT | Design | L | A gold penalty requires the same persistent wallet used between bouts. |
| Decay | DECAY | Timing | F | Resolve the held-card damage at planning lock and check immediate defenses. |
| Doubt | DOUBT | Timing | A, F | Apply owner-side Weak at lock before incoming and outgoing hits resolve. |
| Enthralled | ENTHRALLED | Clean | — | Enforce first-play restriction in the owner's private hand. |
| Folly | FOLLY | Clean | — | Keep native opening-hand and play restrictions. |
| Greed | GREED | Clean | — | Keep native dead-draw and removal restrictions. |
| Guilty | GUILTY | Design | L | Decide whether a duel counts toward the combat expiry counter. |
| Injury | INJURY | Clean | — | Keep as an unplayable draw. |
| Normality | NORMALITY | Clean | — | Enforce the owner's planning card limit using native play counting. |
| Poor Sleep | POOR_SLEEP | Clean | — | An unplayable retained card remains a local hand constraint. |
| Regret | REGRET | Timing | F | Count held cards at planning lock and record owner-side HP loss. |
| Shame | SHAME | Timing | F | The curse supplies player-side Frail. Give it a full following planning turn after it triggers. |
| Spore Mind | SPORE_MIND | Clean | — | Keep its native curse and Exhaust behavior. |
| Writhe | WRITHE | Clean | — | Keep as a native forced opening dead draw. |

## Status (12)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Beckon | BECKON | Timing | F | If injected into a duel, use the held-card HP-loss event at planning lock. |
| Burn | BURN | Timing | F | Resolve held-card damage at planning lock with the native defense treatment. |
| Dazed | DAZED | Clean | — | Keep the native dead-draw and Ethereal behavior. |
| Debris | DEBRIS | Clean | — | Keep as a local draw tax if present. |
| Frantic Escape | FRANTIC_ESCAPE | PvE | I | Requires the Sandpit encounter state. |
| Infection | INFECTION | Timing | F | Resolve the held-card damage at lock if a source can put it in a duel. |
| Slimed | SLIMED | Clean | — | Pay the local cost, draw and remove the card with its native keyword. |
| Soot | SOOT | Clean | — | Keep as a local dead draw. |
| Toxic | TOXIC | Timing | F | Resolve the held-card damage at lock if present. |
| Void | VOID | Clean | — | Charge its energy penalty on draw. |
| Wither | WITHER | Timing | F | Resolve the held-card damage at lock if present. |
| Wound | WOUND | Clean | — | Keep as a local unplayable card. |

## Generated and token (14)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Disintegration | DISINTEGRATION | Timing | F | An injected copy needs an owner-side end-of-planning damage event. |
| Fuel | FUEL | Clean | — | Credit energy now. |
| Giant Rock | GIANT_ROCK | Clean | — | Queue its single hit if generated. |
| Luminesce | LUMINESCE | Clean | — | Credit energy now. |
| Mind Rot | MIND_ROT | Clean | — | Apply the local draw reduction at the normal draw hook if present. |
| Minion Dive Bomb | MINION_DIVE_BOMB | Timing | I | Queue the hit from its actual source and check generated-card availability. |
| Minion Sacrifice | MINION_SACRIFICE | Clean | — | Grant Block in the current planning turn. |
| Minion Strike | MINION_STRIKE | Clean | — | Draw immediately and queue the hit. |
| Shiv | SHIV | Clean | — | Queue one hit per Shiv and exhaust the card at play. |
| Sloth | SLOTH | Clean | — | Apply the owner's local card-count constraint if present. |
| Soul | SOUL | Clean | — | Draw now with native Exhaust behavior. |
| Sovereign Blade | SOVEREIGN_BLADE | Timing | B | Capture this Blade instance's Forge and modifiers at commitment. |
| Sweeping Gaze | SWEEPING_GAZE | Design | I, K | Queue an Osty-sourced hit and resolve a legal target deterministically. Decide whether it survives Osty's loss. |
| Waste Away | WASTE_AWAY | Clean | — | Apply the owner's energy reduction during normal refresh if present. |
