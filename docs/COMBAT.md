# PvP combat rules

Working rules for the first paper prototype. Both players play their current hand while defending against the opponent's previous hand. Offensive effects are announced before they can hurt the defender. Defensive effects can help against the attack already coming in.

See the [card audit](CARD-AUDIT.md) for card-by-card evaluations and proposed rulings for shared edge cases.

## Round order

1. **Start the round.** Refresh energy, draw, and clear leftover Block according to the usual start-of-turn rules. Show the incoming damage before Block, a generic icon for pending debuffs, and known hazards such as Poison ticks, retaliation, and Doom already on the player. Hands and new plays stay private.
2. **Play cards concurrently.** Use the normal card animations and show projected damage, HP loss, and debuffs in a clearly marked planning preview. Process your cards in play order. Block, Buffer, Intangible, and defensive uses of Weak or Strength Down help immediately. If a hit would grant you defense, calculate that benefit from the preview and apply it now. Build the next offensive sequence alongside these immediate effects.
3. **Lock in.** End Turn commits your plays. Before resolving any hits, record the Doom already applied to each player. New offensive plays cannot increase the damage the opponent already chose how to defend against.
4. **Trade hits.** Resolve each committed sequence in card order, preserving individual hits and their attached effects. Resolve both sides' committed hits before checking for defeat. Then resolve qualifying retaliation, Poison, and any eligible Doom checks. Animation order and who pressed End Turn first have no bearing on the result.
5. **Close the clash.** Tick turn-based effects once, clear one-clash effects, and check both players for defeat. If both players go down, the bout is a draw. If both survive, reveal the new sequences as next round's intents.

**Opening round.** Both players start with empty incoming queues. Once both players end their turns, tick statuses and expire temporary effects as usual, then reveal the attacks for round two. The first queued hits land at the end of round two. You can waste Block or a one-turn status on the opening, just as you can against a boss with no attack intent. A pending offensive debuff starts its duration when applied.

**Preview versus clash.** During planning, animate your new attack against a projected opponent. Projected HP loss and debuffs do not change the opponent's shared combat state. Once both players lock in, show the real exchange from the previous round. Your immediate defenses stay in place even if the attack that generated them is fully blocked when it eventually lands. Apply each defensive benefit once.

## Effect timing

| Effect | Rule |
|---|---|
| **Strike and other attacks** | Queue damage for the next clash. Keep the order and identity of each hit internally, even when the intent displays a total. |
| **Block** | Gain it immediately and spend it against the current incoming hits. |
| **Vulnerable** | A newly played Bash can make the target count as Vulnerable for a current defensive check such as Colossus. Its offensive application remains in the queued sequence, after Bash's hit, where it boosts later attacks such as Strike. This is one application. It cannot raise the damage of attacks already announced for the current clash. Start its duration count when the offensive application lands. After that clash, 2 Vulnerable becomes 1. |
| **Weak** | Apply immediately for the current clash, including when the card also queues attack damage. Preview the reduction per hit. If 2 Weak is applied, it becomes 1 after the trade and still reduces the weakened player's queued attack when it lands next round. |
| **Strength Down** | Apply immediately to the opponent's hits in the current clash. Restore temporary Strength loss afterward. Permanent loss carries forward. |
| **Colossus** | Gain Block now. Its protection reads whether the attacker counts as Vulnerable during your defensive plays, including from a Bash you just played. It expires after this clash. |
| **Fisticuffs and defensive on-hit effects** | Calculate the defensive payoff from the projected hit during play and grant it for this clash. Queue the actual hit for next clash. A blocked hit next round neither reverses the earlier defense nor awards it again. |
| **Buffer and Intangible** | Activate immediately. Resolve against individual qualifying hits or HP-loss events so hit order can matter. |
| **Thorns and Reflect** | Retaliation must be visible before the opponent chooses the attack that can trigger it. A newly played card's Block helps immediately. Its retaliation is announced for later attack choices and follows eligible attacks into the clash where they land. Earlier commitments are exempt. Once eligible hits land, backlash is automatic and resolves after the main hits. |
| **Osty** | Treat Osty as the Necrobinder's shield. An area hit applies once to that side, with no separate hit on Osty. Osty's attacks still land once committed, even if he is sacrificed or destroyed before impact. |
| **Poison** | Show Poison as a labeled contribution to incoming damage. Block can absorb it. Ordinary Poison already active at lock ticks after the main hits. Fresh stacks wait until the next clash for an ordinary tick. A forced tick, such as Outbreak's, is queued and announced as damage. |
| **Doom** | Use the applied Doom total at lock as the threshold for this clash. After the clash's damage, check HP against that threshold. Doom added during the clash changes the displayed total for next round and cannot contribute to this execution check. |
| **Damage from effects** | Include damage from an offensive trigger in the announced sequence. A defensive effect can resolve immediately, but any extra damage it generates still needs an announced window. The precise trigger timing needs a playtest. |
| **Excluded effects and cards** | Expose and Stun stay out of the duel pool, including random generation. Only define rules for other debuffs if included player cards, relics, or potions can actually apply them. |

## Worked exchanges

### Strike and Defend

You see 18 incoming and play two Defends and a Strike. You gain 10 Block now, lose 8 HP in the clash, and announce a 6-base-damage Strike for next round. The opponent can respond to that Strike before it lands.

### Bash into Colossus

Player 1 opens with three Strikes. Player 2 opens with Bash then Strike. Round two begins with Player 1 facing **17 + debuff** (8 from Bash, then 9 from the Vulnerable-boosted Strike) and Player 2 facing **18**.

Player 1 plays Bash and Colossus. Bash makes Player 2 count as Vulnerable for Colossus immediately. Colossus reduces Player 1's incoming damage and grants Block. Player 2 still defends against the announced 18. Player 1's new Bash damage joins the round-three intent. Its queued Vulnerable applies in card order when that sequence lands.

### Thorns into a multi-hit attack

Player 1 sees five incoming hits in round two and plays a card that grants Block and Thorns. The Block works this round. The new Thorns cannot punish those five hits or attacks Player 2 commits before seeing it. When Thorns is revealed at the start of round three, Player 2 can choose a heavy single hit, a non-attack effect, or accept the backlash. Eligible round-three attacks trigger retaliation when they land in clash four.

### Fisticuffs and a blocked hit

Fisticuffs previews a hit that earns 8 Block. The player gains those 8 Block for the current clash and announces the hit for next round. If the rival blocks all of that hit, the Block already earned still stands. The actual hit awards no additional Block.

### Fresh Doom crosses the threshold

A player has 15 HP and 10 Doom at lock. A clash adds 10 Doom and leaves their HP at 15. The execution check uses 10, so they get another turn and see 20 Doom on their status bar. If they still have 20 Doom when the next clash locks, that is the threshold for its execution check.

### Double knockout

Both players enter the clash at 5 HP with 10 damage incoming and no protection. Both committed attacks land and the bout is a draw. The same defeat check includes retaliation and eligible end-of-clash damage.

## First paper tests

- Check whether each player can account for the damage they took from their intent, their defensive plays, and the revealed clash log.
- Test Weak and Strength Down against multi-hit attacks. Confirm per-hit rounding and duration ticks.
- Test Bash into Colossus while old attacks are queued. Confirm Colossus helps immediately and the old outgoing damage stays at its advertised ceiling.
- Test temporary Reflect, persistent Thorns, and an attack queued before the reveal. Decide the duration and display for temporary retaliation after seeing the exchange.
- Hide a defense that will fully block next round's Fisticuffs hit. Verify its planning preview still grants current Block, and the landing hit never pays it again.
- Verify an area attack reaches the Necrobinder's defense once and an Osty attack committed before his sacrifice still lands. Test overflow through both Block and Osty's shield to pin down routing.
- Test old Doom plus fresh Doom in the same clash, including a hit that brings HP below the old threshold. Test Block against ordinary and forced Poison ticks to settle their ordering and decay when combined.
- Test damage powers triggered by immediate Weak to pin down the handoff from a defensive play to the next announced sequence.
